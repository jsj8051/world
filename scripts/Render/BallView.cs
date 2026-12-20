using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using World.H3Grid;
using World.Utils;
using World.Utils.H3;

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
	float[] _elevation;      // 逐格海拔（米）；重烘读同一份引用，换实例走 SetElevationSource
	MapMode _mode;            // 取色函数；构造注入初值，之后由 SetMode 切换，恒非 null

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

	/// <summary>海拔源直供构造：任意逐格海拔数组（米）＋ 初始地图模式（取色策略）。
	/// 初始模式由装配层注入；本类不内置默认模式——那会绑定具体模式类，且坞高亮与实际画面不一致。</summary>
	public BallView(Ball ball, float[] elevationM, MapMode initialMode, float lodNearRatio, float backfaceCullRatio)
	{
		_ball = ball;
		_elevation = elevationM ?? throw new ArgumentNullException(nameof(elevationM));
		_mode = initialMode ?? throw new ArgumentNullException(nameof(initialMode));
		_lodNearRatio = lodNearRatio;
		_backfaceCullRatio = backfaceCullRatio;
	}

	/// <summary>视图持有的球（诊断工具与拾取需要）。</summary>
	public Ball Ball => _ball;

	int _visDiag;   // 诊断打印限次

	/// <summary>建 122 块 + 两档网格（首帧全量）。</summary>
	public void BuildChunks()
	{
		BeginBuild();
		while (!StepBuild(1000)) { }
	}

	// 分帧构建：颜色纹理分片 → 逐块网格；进度用于加载反馈
	byte[] _colorBytes;
	int _colorCursor;
	bool _colorsReady;
	ulong[] _res0Order;
	int _chunkCursor;

	/// <summary>准备分帧构建：分配颜色缓冲、重置块游标；不创建任何网格。</summary>
	public void BeginBuild()
	{
		if (_res0Order != null) return;
		AddChild(_cells);
		_mode.BeginBake();
		_cells.Visible = _mode is not TerrainMode;
		int n = _ball.CellIds.Length;
		_texW = (int)Math.Ceiling(Math.Sqrt(n));
		_texH = (n + _texW - 1) / _texW;
		_colorsReady = _mode is TerrainMode;
		if (!_colorsReady) _colorBytes ??= new byte[_texW * _texH * 4];
		_colorCursor = _colorsReady ? n : 0;
		_res0Order = H3.GetRes0Cells();
		_chunkCursor = 0;
	}

	/// <summary>在给定毫秒预算内推进颜色/网格；返回是否全部完成。</summary>
	public bool StepBuild(double budgetMs)
	{
		var watch = Stopwatch.StartNew();
		int n = _ball.CellIds.Length;

		if (!_colorsReady)
		{
			while (_colorCursor < n && watch.Elapsed.TotalMilliseconds < budgetMs)
			{
				int end = Math.Min(n, _colorCursor + 8192);
				WriteCellColors(_colorCursor, end);
				_colorCursor = end;
			}
			if (_colorCursor < n) return false;
			UploadCellColors();
			_colorsReady = true;
		}

		while (_chunkCursor < _res0Order.Length && watch.Elapsed.TotalMilliseconds < budgetMs)
			BuildChunkBatch();
		if (_chunkCursor < _res0Order.Length) return false;
		SyncSurface();
		return true;
	}

	/// <summary>分帧构建进度 0–1（颜色与网格各半）。</summary>
	public float BuildProgress
	{
		get
		{
			if (_res0Order == null || _res0Order.Length == 0) return 0f;
			float color = (float)_colorCursor / Math.Max(1, _ball.CellIds.Length);
			float chunks = (float)_chunkCursor / _res0Order.Length;
			return _mode is TerrainMode ? chunks : 0.5f * color + 0.5f * chunks;
		}
	}

	/// <summary>分帧构建的总项数：颜色纹理 + 每个 res0 块。</summary>
	public int BuildTotal => _res0Order == null ? 0 : _res0Order.Length + 1;

	public int BuildStep => (_colorsReady ? 1 : 0) + _chunkCursor;

	public string BuildStage => _colorsReady ? "网格装配" : "颜色纹理";

	// 每帧：剔除 + LOD（先判可见再定档；两档节点互斥显示）
	public void UpdateVisibility(Camera3D camera)
	{
		if (camera == null || _chunks.Count == 0) return;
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

	/// <summary>网格拓扑在球壳生命周期内固定，世界发布后只需刷新场数据。</summary>
	public void Rebuild() => RefreshColors();

	/// <summary>重烘当前地表或专题图，保留静态拓扑。</summary>
	public void RefreshColors()
	{
		if (_res0Order == null) return;
		if (_mode is not TerrainMode) BakeCellColors();
		else _colorsReady = true;
		SyncSurface();
	}

	void SyncSurface()
	{
		if (_mode is TerrainMode mode)
		{
			if (_terrain == null)
			{
				_terrain = new TerrainSurface(_ball);
				AddChild(_terrain);
			}
			_terrain.Bake(mode.Facts);
			_terrain.Visible = true;
			_cells.Visible = false;
		}
		else
		{
			if (_terrain != null) _terrain.Visible = false;
			_cells.Visible = true;
		}
	}

	/// <summary>切换球面表现，按需重烘。</summary>
	public void SetMode(MapMode mode)
	{
		_mode = mode ?? throw new ArgumentNullException(nameof(mode));
		RefreshColors();
	}

	/// <summary>LOD 近距比例：距离 &lt; 球半径 × 此值即用高档。只改判据，下一帧生效。</summary>
	public void SetLodRatio(float v) => _lodNearRatio = v;

	/// <summary>背面剔除比例（保留接口；剔除不读此值，见 UpdateVisibility 的角限）。</summary>
	public void SetBackfaceRatio(float v) => _backfaceCullRatio = v;

	/// <summary>重绑海拔源（重算换了数组实例后调用；随后的重烘/查询读新数组）。</summary>
	public void SetElevationSource(float[] elevationM) =>
		_elevation = elevationM ?? throw new ArgumentNullException(nameof(elevationM));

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

	// 专题图始终按格号寻址。切换参数和月份时沿用同一份缓冲和同一张 GPU 纹理。
	ImageTexture _cellTexture;
	int _texW, _texH;

	void BakeCellColors()
	{
		_mode.BeginBake();
		_colorBytes ??= new byte[_texW * _texH * 4];
		WriteCellColors(0, _ball.CellIds.Length);
		UploadCellColors();
		_colorCursor = _ball.CellIds.Length;
		_colorsReady = true;
	}

	void WriteCellColors(int start, int end)
	{
		for (int i = start; i < end; i++)
		{
			Color c = _mode.CellColorAt(i).SrgbToLinear();
			int o = i * 4;
			_colorBytes[o] = (byte)Math.Round(c.R * 255f);
			_colorBytes[o + 1] = (byte)Math.Round(c.G * 255f);
			_colorBytes[o + 2] = (byte)Math.Round(c.B * 255f);
			_colorBytes[o + 3] = 255;
		}
	}

	void UploadCellColors()
	{
		using var image = Image.CreateFromData(_texW, _texH, false, Image.Format.Rgba8, _colorBytes);
		if (_cellTexture == null)
		{
			_cellTexture = ImageTexture.CreateFromImage(image);
			SharedMaterial().SetShaderParameter("cell_colors", _cellTexture);
		}
		else _cellTexture.Update(image);
	}

	// 仅并行计算几何数组。网格上传、节点创建和场景树操作统一在主线程，按基格顺序执行。
	void BuildChunkBatch()
	{
		int start = _chunkCursor;
		int count = Math.Min(8, _res0Order.Length - start);
		var geometry = new (CellMeshGeometry High, CellMeshGeometry Low)[count];
		Parallel.For(0, count, offset =>
		{
			ulong parent = _res0Order[start + offset];
			geometry[offset].High = CellMeshGeometry.Build(_ball, parent, _ball.Res, _texW, _texH);
			if (_ball.Res > 0)
				geometry[offset].Low = CellMeshGeometry.Build(_ball, parent, _ball.Res - 1, _texW, _texH);
		});
		foreach (var (high, low) in geometry)
		{
			ulong parent = _res0Order[_chunkCursor++];
			var chunk = new Chunk
			{
				Dir = CellQuery.CellDir(parent),
				Hi = AddChunkMesh(high, $"c{parent:X}_hi", true),
				Lo = low == null ? null : AddChunkMesh(low, $"c{parent:X}_lo", false)
			};
			_chunks.Add(chunk);
		}
	}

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
