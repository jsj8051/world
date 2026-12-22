using Godot;
using System;
using System.Collections.Generic;
using World.Logic;
using World.H3Grid;
using World.Utils;

namespace World.Render;

/// <summary>
/// 地形和连续标量共用格心三角网，离散专题图使用分块的 H3 格面。
/// 两种表现共用世界坐标、点选和高亮，分别持有自己的材质。
/// </summary>
public sealed partial class BallView : Node3D   // partial 是 Godot 源生成器的要求（GD0001）
{
	readonly Ball _ball;
	readonly Node3D _cells = new() { Name = "CellFields" };
	ArrayMesh _centerMesh;
	ScalarSurface _scalar;
	internal ScalarSurface ActiveField => _scalar?.Visible == true ? _scalar : null;
	TerrainSurface _terrain;
	TerrainSurfaceRule _terrainRule;
	TerrainMeshUpload _terrainUpload;
	readonly LatestTask<MapSurfaceData> _surface = new();
	WorldFacts _terrainFacts;
	CellMeshStream _meshStream;
	double _lastChunkMs;
	int _chunkCount;
	Rgba8Texture _cellTexture;
	bool _released;

	float _lodNearRatio;        // 近距 = 球半径 × 此值（LOD 判据）
	readonly float _backfaceCullRatio;   // 球缘余量相对于本档最大格角半径的倍数

	// 分块（res0 基格，122 块；每块两档网格）
	sealed class Chunk
	{
		public CellMeshBounds HighBounds;
		public CellMeshBounds LowBounds;
		public MeshInstance3D Hi;    // 高档网格（本档子格面）
		public MeshInstance3D Lo;    // 低档网格（res-1 子格面；最低档球为 null）
		public bool IsHi = true;     // 当前显示档
		public bool VisNow = true;   // 上一帧剔除结果（未变不写属性）

		public void ApplyLod(SphereHorizon horizon, bool highDetail)
		{
			var bounds = highDetail ? HighBounds : LowBounds;
			bool visible = horizon.Intersects(bounds.Axis, bounds.AngularRadius);
			if (visible != VisNow || highDetail != IsHi)
			{
				Hi.Visible = visible && highDetail;
				if (Lo != null) Lo.Visible = visible && !highDetail;
				VisNow = visible;
				IsHi = highDetail;
			}
		}
	}

	readonly List<Chunk> _chunks = new();
	float _highInnerRatio = 1f;
	float _lowInnerRatio = 1f;

	internal BallView(Ball ball, float lodNearRatio, float backfaceCullRatio)
	{
		_ball = ball ?? throw new ArgumentNullException(nameof(ball));
		_lodNearRatio = lodNearRatio;
		_backfaceCullRatio = backfaceCullRatio;
		_cells.Visible = false;
		AddChild(_cells);
	}

	public Ball Ball => _ball;

	internal void SetZoomBlend(MapZoomBlend zoom)
	{
		if (_terrainRule != null) _terrain.SetDetail(_terrainRule, zoom);
	}

	internal void CancelPreparation()
	{
		_surface.Cancel();
		ReleaseTerrainUpload();
	}

	internal void PrepareSurface(MapMode mode, MapMode displayed)
	{
		var facts = mode.Facts;
		if (!ReferenceEquals(facts.Ball, _ball)) throw new ArgumentException("地图网格与当前球壳不一致。", nameof(mode));
		bool terrain = mode.Layers.Surface == MapSurfaceLayer.Terrain;
		bool cells = !terrain && mode.Layers.SurfaceRule is not ScalarSurfaceRule;
		bool reuseColors = cells && _cellTexture != null && displayed != null && mode.CanReuseCellColorsFrom(displayed);
		if (reuseColors || (terrain && ReferenceEquals(facts, _terrainFacts))) return;
		bool needTopology = _centerMesh == null;
		bool prepareBindings = cells && _cellTexture == null;
		_surface.Start(token =>
		{
			if (prepareBindings) DeviceTexture.PrepareBindings();
			return MapSurfaceData.Prepare(mode, needTopology, token);
		});
		if (cells) StartChunks();
	}

	void StartChunks()
	{
		if (_meshStream != null || _chunkCount > 0) return;
		_meshStream = new CellMeshStream(_ball);
		_chunkCount = _meshStream.Count;
	}

	/// <summary>只消费已就绪的结果。网格未齐时保持上一张完整地图。</summary>
	internal bool TryApplySurface(MapMode mode, TimeBudget budget)
	{
		if (budget.Expired) return false;
		bool terrain = mode.Layers.Surface == MapSurfaceLayer.Terrain;
		bool scalar = mode.Layers.SurfaceRule is ScalarSurfaceRule;
		bool cells = !terrain && !scalar;
		bool ready = cells ? TryPrepareCellSurface(budget) : TryPrepareCenterSurface(mode, budget);
		if (!ready) return false;
		_terrainRule = terrain ? mode.Layers.SurfaceRule as TerrainSurfaceRule ?? WorldMapLayers.LandAndWater : null;
		if (_terrain != null) _terrain.Visible = terrain;
		if (_scalar != null) _scalar.Visible = scalar;
		_cells.Visible = cells;
		return true;
	}

	bool TryPrepareCellSurface(TimeBudget budget)
	{
		// 首张格色纹理在分块仍隐藏时创建。只上传真实数据，下一轮才切换图层与拾取。
		if (_cellTexture == null)
		{
			if (_surface.TryTake(out var first)) BindCellColors(first.Texture);
			else UploadChunks(budget);
			return false;
		}
		if (_meshStream != null)
		{
			UploadChunks(budget);
			return false;
		}
		// 首次上传后可能已换请求。有新任务时必须等它交付，再原地更新并同步切换。
		if (!_surface.Pending) return true;
		if (!_surface.TryTake(out var data)) return false;
		_cellTexture.Update(data.Texture.Pixels);
		return true;
	}

	void BindCellColors(MapTextureData data)
	{
		_cellTexture = new Rgba8Texture(data.Width, data.Height, data.Pixels);
		using Variant colors = _cellTexture.Texture;
		SharedMaterial().SetShaderParameter("cell_colors", colors);
	}

	bool TryPrepareCenterSurface(MapMode mode, TimeBudget budget)
	{
		if (_surface.Pending)
		{
			if (!_surface.TryTake(out var data)) return false;
			if (data.TerrainParts != null) _terrainUpload = new TerrainMeshUpload(data);
			else UploadCenterFields(mode, data.Texture);
		}
		return _terrainUpload == null || TryFinishCenterMesh(mode, budget);
	}

	bool TryFinishCenterMesh(MapMode mode, TimeBudget budget)
	{
		try
		{
			if (!_terrainUpload.TryFinish(budget, out var mesh)) return false;
			_centerMesh = mesh;
			UploadCenterFields(mode, _terrainUpload.Fields);
			ReleaseTerrainUpload();
			return true;
		}
		catch
		{
			ReleaseTerrainUpload();
			throw;
		}
	}

	void ReleaseTerrainUpload()
	{
		_terrainUpload?.Dispose();
		_terrainUpload = null;
	}

	void UploadCenterFields(MapMode mode, MapTextureData texture)
	{
		if (mode.Layers.SurfaceRule is ScalarSurfaceRule rule)
		{
			if (_scalar == null)
			{
				_scalar = new ScalarSurface(_centerMesh) { Visible = false };
				AddChild(_scalar);
			}
			_scalar.Upload(rule.Scale, rule.UseLandMask, texture);
		}
		else
		{
			if (_terrain == null)
			{
				_terrain = new TerrainSurface(_centerMesh) { Visible = false };
				AddChild(_terrain);
			}
			_terrain.Upload(texture);
			_terrainFacts = mode.Facts;
		}
	}

	/// <summary>自然地形已可交互后，利用后续帧的小块预算提前装配专题图。</summary>
	internal void WarmUpChunks(TimeBudget budget)
	{
		StartChunks();
		UploadChunks(budget);
	}

	void UploadChunks(TimeBudget budget)
	{
		if (_meshStream == null) return;
		while (budget.CanStart(_lastChunkMs))
		{
			double start = budget.ElapsedMs;
			if (!_meshStream.TryConsume(UploadChunk)) break;
			_lastChunkMs = budget.ElapsedMs - start;
		}
		if (_chunks.Count < _chunkCount) return;
		_meshStream.Dispose();
		_meshStream = null;
	}

	void UploadChunk(CellMeshChunk part)
	{
		var chunk = new Chunk
		{
			HighBounds = part.High.Bounds,
			LowBounds = part.Low?.Bounds ?? part.High.Bounds,
			Hi = AddChunkMesh(part.High, $"c{part.Parent:X}_hi", true),
			Lo = part.Low == null ? null : AddChunkMesh(part.Low, $"c{part.Parent:X}_lo", false)
		};
		_highInnerRatio = MathF.Min(_highInnerRatio, chunk.HighBounds.InnerRadiusRatio);
		_lowInnerRatio = MathF.Min(_lowInnerRatio, chunk.LowBounds.InnerRadiusRatio);
		_chunks.Add(chunk);
	}

	internal int ChunkCount => _chunkCount;
	internal int UploadedChunks => _chunks.Count;

	internal void ReleaseResources()
	{
		if (_released) return;
		_released = true;
		CancelPreparation();
		_meshStream?.Dispose();
		_meshStream = null;
		foreach (var chunk in _chunks)
		{
			ReleaseMesh(chunk.Hi);
			ReleaseMesh(chunk.Lo);
		}
		_chunks.Clear();
		_terrain?.ReleaseResources();
		_scalar?.ReleaseResources();
		_centerMesh?.Dispose();
		ReleaseMesh(_highlight);
		_mat?.SetShaderParameter("cell_colors", default);
		_mat?.Dispose();
		_cellTexture?.Dispose();
		_ringMat?.Dispose();
		_ringMat = null;
	}

	static void ReleaseMesh(MeshInstance3D node)
	{
		if (node == null) return;
		var mesh = node.Mesh;
		node.Mesh = null;
		node.MaterialOverride = null;
		mesh?.Dispose();
	}

	public override void _ExitTree() => ReleaseResources();

	// 每帧：剔除 + LOD（先判可见再定档；两档节点互斥显示）
	public void UpdateVisibility(Camera3D camera)
	{
		if (camera == null) return;
		SyncRingViewport(camera.GetViewport());   // 环带恒 px 依赖 u_viewport；尺寸变了才写
		if (!_cells.Visible) return;
		Vector3 eye = ToLocal(camera.GetCameraTransform().Origin);
		float distance = eye.Length();
		bool highDetail = _ball.Res == 0 || distance < _ball.Radius * _lodNearRatio;
		float ratio = highDetail ? _highInnerRatio : _lowInnerRatio;
		// 近裁剪面切入球面时，前侧可能被裁掉，不能假定它仍遮挡背面。
		var horizon = camera.Projection == Camera3D.ProjectionType.Perspective && distance > _ball.Radius + camera.Near
			? SphereHorizon.FromEye(eye, _ball.Radius, ratio, _backfaceCullRatio)
			: SphereHorizon.Unrestricted;
		foreach (var chunk in _chunks) chunk.ApplyLod(horizon, highDetail);
	}

	/// <summary>LOD 近距比例：距离 &lt; 球半径 × 此值即用高档。只改判据，下一帧生效。</summary>
	public void SetLodRatio(float v) => _lodNearRatio = v;

	/// <summary>格 id → 全局下标（逻辑层数组对位查询）；格表外返回 −1。</summary>
	public int PickCellIndex(ulong cell) => _ball.TryGetCellIndex(cell, out int i) ? i : -1;

	/// <summary>屏幕点 → 命中格 id；未命中返回 null。委托 <see cref="CellQuery.PickCell"/>。</summary>
	public ulong? PickCell(Vector2 screenPos, Camera3D camera) => CellQuery.PickCell(_ball, screenPos, camera);

	MeshInstance3D AddChunkMesh(CellMeshGeometry geometry, string name, bool visible)
	{
		var mesh = new ArrayMesh();
		MeshSurfaceUpload.Add(mesh, Mesh.PrimitiveType.Triangles, geometry.Positions, geometry.Indices, geometry.Uvs);
		mesh.SurfaceSetMaterial(0, SharedMaterial());
		var node = new MeshInstance3D { Name = name, Mesh = mesh, Visible = visible };
		_cells.AddChild(node);
		return node;
	}

	// 材质：Unshaded 平光 shader，每个视图独立绑定数据纹理。
	static Shader _shader;
	ShaderMaterial _mat;
	ShaderMaterial SharedMaterial()
	{
		if (_mat != null) return _mat;
		if (_shader == null)
		{
			_shader = new Shader
			{
				Code = """
					shader_type spatial;
					render_mode unshaded, cull_disabled;   // 双面保险（背面经济性由块级剔除承担）
					uniform sampler2D cell_colors : filter_nearest, repeat_disable;
					void fragment() { ALBEDO = texture(cell_colors, UV).rgb; }   // 直采格色（已 linear）
					""",
			};
		}
		_mat = new ShaderMaterial { Shader = _shader };
		return _mat;
	}

	// 选中高亮：球面上贴地的闭合环带（几何生成在 CellQuery.AddCellRing，纯函数）。
	// 本节只管 MeshInstance3D 的生命周期与材质。
	MeshInstance3D _highlight;
	ulong? _ringCell;
	ShaderMaterial _ringMat;
	Vector2 _ringViewport = Vector2.Zero;

	/// <summary>选中格高亮：贴地闭合环带（只描边界，不填整格）；传 null 隐藏。</summary>
	public void HighlightCell(ulong? cell)
	{
		if (_released) return;
		if (_highlight == null)
		{
			// 名字要稳定：诊断（CellHighlightDiag）与调试靠它在场景树里定位环带
			_highlight = new MeshInstance3D { Name = CellQuery.HighlightNodeName, Visible = false };
			AddChild(_highlight);
		}
		if (cell == null)
		{
			_highlight.Visible = false;
			return;
		}
		if (_ringCell == cell)
		{
			_highlight.Visible = true;
			return;
		}
		if (!EnsureRingMaterial()) return;   // shader 缺失 ⇒ 宁可不画，也不退回整格扇面

		ulong c = cell.Value;
		var dir = CellQuery.CellDir(c);

		var verts = new List<Vector3>(16);
		var norms = new List<Vector3>(16);
		var uvs = new List<Vector2>(16);
		var uv2 = new List<Vector2>(16);
		var cols = new List<Color>(16);
		var idx = new List<int>(24);
		CellQuery.AddCellRing(verts, norms, uvs, uv2, cols, idx, c, dir, _ball.Radius,
			CellQuery.HighlightWidthPx, CellQuery.HighlightColor, CellQuery.HighlightDepthBias);

		var ring = new ArrayMesh();
		MeshSurfaceUpload.Add(ring, Mesh.PrimitiveType.Triangles, verts.ToArray(), idx.ToArray(),
			uvs.ToArray(), norms.ToArray(), uv2.ToArray(), cols.ToArray());
		var previous = _highlight.Mesh;
		_highlight.Mesh = ring;
		previous?.Dispose();
		_ringCell = cell;
		_highlight.MaterialOverride = _ringMat;
		_highlight.Visible = true;
		SyncRingViewport(GetViewport());
	}

	bool EnsureRingMaterial()
	{
		if (_ringMat != null) return true;
		if (!ShaderMaterialFactory.TryCreate(CellQuery.HighlightShaderPath, "[HIGHLIGHT]", out _ringMat)) return false;
		_ringMat.RenderPriority = 100;
		_ringMat.SetShaderParameter("u_core", CellQuery.HighlightCore);
		_ringMat.SetShaderParameter("u_edge", 1.0f);
		_ringMat.SetShaderParameter("u_edge_gain", 1.0f);      // 不取河流的"边缘提亮"：那是水色效果
		_ringMat.SetShaderParameter("u_viewport", new Vector2(1920f, 1080f));
		return true;
	}

	// 恒 px 依赖 u_viewport；尺寸变了只改 uniform，不重烘几何（窗口缩放/切档都要跟上）。
	void SyncRingViewport(Viewport vp)
	{
		if (_ringMat == null || vp == null) return;
		var size = (Vector2)vp.GetTexture().GetSize();
		if (size == _ringViewport) return;
		_ringViewport = size;
		_ringMat.SetShaderParameter("u_viewport", size);
	}
}
