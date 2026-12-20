using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using World.Logic;
using World.H3Grid;
using World.Utils;

namespace World.Render;

/// <summary>
/// 地形使用相邻格心组成的连续球面，专题图使用分块的 H3 格面。
/// 两种表现共用世界坐标、点选和高亮，分别持有自己的材质。
/// </summary>
public sealed partial class BallView : Node3D   // partial 是 Godot 源生成器的要求（GD0001）
{
	readonly Ball _ball;
	readonly Node3D _cells = new() { Name = "CellFields" };
	TerrainSurface _terrain;
	float[] _elevation;
	readonly LatestTask<MapSurfaceData> _surface = new();
	WorldFacts _terrainFacts;
	CellMeshStream _meshStream;
	int _chunkCount;
	ImageTexture _cellTexture;

	float _lodNearRatio;        // 近距 = 球半径 × 此值（LOD 判据）
	float _backfaceCullRatio;   // 保留接口；剔除读角限（见 UpdateVisibility），不读此值

	// 分块（res0 基格，122 块；每块两档网格）
	sealed class Chunk
	{
		public Vector3 Dir;          // 基格中心单位方向（剔除判据用）
		public MeshInstance3D Hi;    // 高档网格（本档子格面）
		public MeshInstance3D Lo;    // 低档网格（res-1 子格面；最低档球为 null）
		public bool IsHi = true;     // 当前显示档
		public bool VisNow = true;   // 上一帧剔除结果（未变不写属性）

		/// <summary>
		/// 应用本帧的剔除与 LOD 结果；返回是否可见（供诊断计数）。
		/// 属性写入是热路径开销 ⇒ 状态未变不写；不做 early-return，否则"跳过写入"与"跳过调用"混成一件事。
		/// </summary>
		public bool ApplyLod(bool visible, bool highDetail)
		{
			if (visible != VisNow || highDetail != IsHi)
			{
				Hi.Visible = visible && highDetail;
				if (Lo != null) Lo.Visible = visible && !highDetail;
				VisNow = visible;
				IsHi = highDetail;
			}
			return visible;
		}
	}

	readonly List<Chunk> _chunks = new();
	float _maxChunkAngular = 0.42f;   // res0 块角半径上限（rad；五边形块略大）
	float _cameraFovMargin = 0.6f;    // 透视余量（rad）：相机在 1.7R、FOV 75° 时能看到半球外约 35° 的侧面

	internal BallView(Ball ball, float[] elevationM, float lodNearRatio, float backfaceCullRatio)
	{
		_ball = ball;
		_elevation = elevationM ?? throw new ArgumentNullException(nameof(elevationM));
		_lodNearRatio = lodNearRatio;
		_backfaceCullRatio = backfaceCullRatio;
		_cells.Visible = false;
		AddChild(_cells);
	}

	public Ball Ball => _ball;
	int _visDiag;

	internal void PrepareSurface(WorldFacts facts, MapMode mode)
	{
		if (!ReferenceEquals(facts.Ball, _ball)) throw new ArgumentException("地图网格与当前球壳不一致。", nameof(facts));
		if (mode is TerrainMode && ReferenceEquals(facts, _terrainFacts))
		{
			_surface.Cancel();
			return;
		}
		bool needTopology = _terrain == null;
		_surface.Start(token => MapSurfaceData.Prepare(facts, mode, needTopology, token));
		if (mode is not TerrainMode) StartChunks();
	}

	void StartChunks()
	{
		if (_meshStream != null || _chunkCount > 0) return;
		_meshStream = new CellMeshStream(_ball);
		_chunkCount = _meshStream.Count;
	}

	/// <summary>只消费已就绪的结果。网格未齐时保持上一张完整地图。</summary>
	internal bool TryApplySurface(WorldFacts facts, MapMode mode, double budgetMs)
	{
		bool terrain = mode is TerrainMode;
		if (!terrain && !UploadChunks(budgetMs)) return false;
		if (_surface.Pending)
		{
			if (!_surface.TryTake(out var data)) return false;
			if (terrain) UploadTerrain(data, facts);
			else UploadCellColors(data.Texture);
		}
		_elevation = facts.HeightM;
		if (_terrain != null) _terrain.Visible = terrain;
		_cells.Visible = !terrain;
		return true;
	}

	void UploadTerrain(MapSurfaceData data, WorldFacts facts)
	{
		if (_terrain == null)
		{
			_terrain = new TerrainSurface(_ball, data.TerrainIndices) { Visible = false };
			AddChild(_terrain);
		}
		_terrain.Upload(data.Texture);
		_terrainFacts = facts;
	}

	void UploadCellColors(MapTextureData data)
	{
		using var image = Image.CreateFromData(data.Width, data.Height, false, Image.Format.Rgba8, data.Pixels);
		if (_cellTexture == null)
		{
			_cellTexture = ImageTexture.CreateFromImage(image);
			SharedMaterial().SetShaderParameter("cell_colors", _cellTexture);
		}
		else _cellTexture.Update(image);
	}

	/// <summary>自然地形已可交互后，利用后续帧的小块预算提前装配专题图。</summary>
	internal void WarmUpChunks(double budgetMs)
	{
		StartChunks();
		UploadChunks(budgetMs);
	}

	bool UploadChunks(double budgetMs)
	{
		if (_meshStream == null) return true;
		long start = Stopwatch.GetTimestamp();
		while (Stopwatch.GetElapsedTime(start).TotalMilliseconds < budgetMs && _meshStream.TryRead(out var part))
		{
			var chunk = new Chunk
			{
				Dir = part.Direction,
				Hi = AddChunkMesh(part.High, $"c{part.Parent:X}_hi", true),
				Lo = part.Low == null ? null : AddChunkMesh(part.Low, $"c{part.Parent:X}_lo", false)
			};
			_chunks.Add(chunk);
		}
		if (_chunks.Count < _chunkCount) return false;
		_meshStream.Dispose();
		_meshStream = null;
		return true;
	}

	internal int ChunkCount => _chunkCount;
	internal int UploadedChunks => _chunks.Count;

	internal void StopPreparing()
	{
		_surface.Cancel();
		_meshStream?.Dispose();
		_meshStream = null;
	}

	public override void _ExitTree() => StopPreparing();

	// 每帧：剔除 + LOD（先判可见再定档；两档节点互斥显示）
	public void UpdateVisibility(Camera3D camera)
	{
		if (camera == null) return;
		SyncRingViewport(camera.GetViewport());   // 环带恒 px 依赖 u_viewport；尺寸变了才写
		if (!_cells.Visible) return;
		Vector3 camPos = camera.GlobalPosition;
		bool near = camPos.Length() < _ball.Radius * _lodNearRatio;
		Vector3 camDir = camPos / Math.Max(camPos.Length(), 1e-6f);
		// 背面剔除：块中心方向与相机方向夹角 θ < 90° + 余量（= 块角半径 + 透视余量）。
		// 不能退回 ratio×0.42 那类固定角：72° < 90° ⇒ 只画球顶帽。
		float margin = _maxChunkAngular + _cameraFovMargin;
		float cosLimit = MathF.Cos(MathF.PI / 2f + margin);

		int visCount = 0;
		foreach (var c in _chunks)
		{
			bool vis = c.Dir.Dot(camDir) > cosLimit;
			bool hi = near || c.Lo == null;
			if (c.ApplyLod(vis, hi)) visCount++;
		}
		if (_visDiag++ < 2)
			GD.Print($"[CULL-DIAG] chunks={_chunks.Count} visible={visCount} near={near} " +
				$"cosLimit={cosLimit:F3} camDist={camPos.Length():F2} R={_ball.Radius}");
	}

	/// <summary>LOD 近距比例：距离 &lt; 球半径 × 此值即用高档。只改判据，下一帧生效。</summary>
	public void SetLodRatio(float v) => _lodNearRatio = v;

	/// <summary>背面剔除比例（保留接口；剔除不读此值，见 UpdateVisibility 的角限）。</summary>
	public void SetBackfaceRatio(float v) => _backfaceCullRatio = v;

	/// <summary>格 id → 全局下标（逻辑层数组对位查询）；格表外返回 −1。</summary>
	public int PickCellIndex(ulong cell) => _ball.TryGetCellIndex(cell, out int i) ? i : -1;

	/// <summary>格 id → 海拔（米）；格表外的格返回 false。</summary>
	public bool TryGetElevation(ulong cell, out float elevM)
	{
		if (_ball.TryGetCellIndex(cell, out int i))
		{
			elevM = _elevation[i];
			return true;
		}
		elevM = 0f;
		return false;
	}

	/// <summary>屏幕点 → 命中格 id；未命中返回 null。委托 <see cref="CellQuery.PickCell"/>。</summary>
	public ulong? PickCell(Vector2 screenPos, Camera3D camera) => CellQuery.PickCell(_ball, screenPos, camera);

	MeshInstance3D AddChunkMesh(CellMeshGeometry geometry, string name, bool visible)
	{
		using var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		arrays[(int)Mesh.ArrayType.Vertex] = geometry.Positions;
		arrays[(int)Mesh.ArrayType.TexUV] = geometry.Uvs;
		arrays[(int)Mesh.ArrayType.Index] = geometry.Indices;
		var mesh = new ArrayMesh();
		mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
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
	ShaderMaterial _ringMat;
	Vector2 _ringViewport = Vector2.Zero;

	/// <summary>选中格高亮：贴地闭合环带（只描边界，不填整格）；传 null 隐藏。</summary>
	public void HighlightCell(ulong? cell)
	{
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

		var am = new ArrayMesh();
		var arr = new Godot.Collections.Array();
		arr.Resize((int)Mesh.ArrayType.Max);
		arr[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
		arr[(int)Mesh.ArrayType.Normal] = norms.ToArray();
		arr[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
		arr[(int)Mesh.ArrayType.TexUV2] = uv2.ToArray();
		arr[(int)Mesh.ArrayType.Color] = cols.ToArray();
		arr[(int)Mesh.ArrayType.Index] = idx.ToArray();
		am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
		_highlight.Mesh = am;
		_highlight.MaterialOverride = _ringMat;
		_highlight.Visible = true;
		SyncRingViewport(GetViewport());
	}

	bool EnsureRingMaterial()
	{
		if (_ringMat != null) return true;
		if (!ShaderMaterialFactory.TryCreate(CellQuery.HighlightShaderPath, "[HIGHLIGHT]", out _ringMat)) return false;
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
