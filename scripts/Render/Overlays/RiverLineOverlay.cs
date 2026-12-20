using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using World.H3Grid;    // Ball（H3 球壳数据层）
using World.Logic;     // RiverGeometry / RiverGraph（水文事实）
using World.Utils;     // SphericalRibbon（球面 ribbon 几何）

namespace World.Render;

// 河流表面叠加：样条几何 + river_surface.gdshader。
// 职责三分：H3 河网决定"河流在哪里"；Spline 决定"看起来怎么连续"（穿过每个 H3 锚点）；
// Shader 决定"屏幕上怎么表现"（恒 px + 边缘柔化）。
// 冻结定义：生产档河流 = res 无关的连续中心线 + res 绑定的 H3 覆盖索引 + 屏幕空间符号宽度；
// 当前不表达物理河宽（res4 下真实河宽是亚格量）⇒ 不建 WidthM / DepthM / BankGeometry / Floodplain。
// 唯一渲染路径：宽度以 px 交给 shader 展开 ⇒ 恒视觉宽度，相机只改 shader 参数、不改几何。
// 河段线宽按所选时段的断面流量轻微变化。
// chain 化 + 边去重：LineCells 是"每河源一条完整路径"，干流段被 N 条线共有，ribbon 下重复边
// = 完全共面的重叠三角形 ⇒ z-fighting；BuildChains 经 nextOf 去重 ⇒ 每条河流边恰好属于一条 chain。
// 图层分层不靠物理抬升，靠 shader 的 NDC 深度偏移（UV2.y）：支流 < 干流 < 河口。
public sealed partial class RiverLineOverlay : MeshInstance3D, IMapLayer
{
	WorldFacts _layerFacts;
	int _month;
	bool _natural;

	public void SetContext(WorldFacts facts, MapMode mode)
	{
		if (facts == null) { Visible = false; return; }
		int month = mode?.SelectedMonth ?? 0;
		if (month > facts.Rivers.MonthlyDischargeM3s.Length) month = 0;
		bool sameWorld = ReferenceEquals(_layerFacts, facts);
		_natural = mode is TerrainMode;
		_shaderMat?.SetShaderParameter("u_natural", _natural);
		if (sameWorld && _month == month) { Visible = _hasData; return; }
		_month = month;
		_layerFacts = facts;
		if (sameWorld && _hasData) BuildScreenSpace();
		else BuildFromFacts(facts.Ball, facts.RiverLines, facts.RiverTopology);
	}

	// 几何完全贴地（lift = 1.0）：物理抬升在掠射角下换算成大横向位移，1.0040 实测近景中位 55px。
	const float SsLiftBranch = 1.0f;
	const float SsLiftMain = 1.0f;
	const float SsLiftMouth = 1.0f;
	// bias 量级由实测扫参确定（墨水判据，res4，目标宽 3.08px）：1e-4 起饱和
	// （与 1e-3 一致 ⇒ 再大无收益，也不会让背面河线穿透）。解析式估算严重偏小，别再按理论调。
	const float DepthBiasBranch = 1.0e-4f;
	const float DepthBiasMain = 2.0e-4f;     // 更大 ⇒ 覆盖支流末端
	const float DepthBiasMouth = 3.0e-4f;
	const string ShaderPath = "res://shaders/river_surface.gdshader";

	static readonly Color TrunkColor = new(0.047f, 0.22f, 0.30f);
	static readonly Color TributaryColor = new(0.093f, 0.29f, 0.37f);
	static readonly Color DryBedColor = new(0.48f, 0.46f, 0.40f);
	static readonly Color MouthColor = new(0.20f, 0.62f, 0.60f);

	// 上次发布的河网（重建网格只读这些缓存；相机变化不再触发重烘）
	Vector3[] _dirs;
	RiverGraph _graph;
	int[] _displayGrades;
	RiverDisplayPath[] _paths;
	float _radius;
	bool _hasData;

	ShaderMaterial _shaderMat;

	void ClearRiverGeometry()
	{
		Visible = false;
		Mesh = null;
		_paths = null;
		_graph = null;
		_dirs = null;
		_displayGrades = null;
		_hasData = false;
	}

	/// <summary>按本次发布的河网重建几何与网格（无河 ⇒ 隐藏）。世界事实换了才调一次。</summary>
	void BuildFromFacts(Ball ball, RiverGeometry geo, RiverGraph graph)
	{
		if (ball == null || geo == null || graph == null || geo.LineCells.Count == 0 || !EnsureShaderMaterial())
		{
			ClearRiverGeometry();
			return;
		}

		var chains = BuildChains(geo, graph, out int conflicts);
		_paths = new RiverDisplayPath[chains.Count];
		Parallel.For(0, chains.Count, i => _paths[i] = new RiverDisplayPath(_layerFacts, chains[i]));

		// 冲突暴露而不是吞掉：保留首条（确定性），非 0 说明上游事实层数据异常。
		if (conflicts > 0)
			GD.PushWarning($"[RIVER] 河网拓扑冲突 {conflicts} 处：同一上游出现多个下游（保留首条）");

		_dirs = ball.CellDirs;
		_graph = graph;
		_displayGrades = RiverDisplayHierarchy.Build(_layerFacts.Rivers);
		_radius = ball.Radius;
		_hasData = true;
		_shaderMat.SetShaderParameter("u_natural", _natural);
		_shaderMat.SetShaderParameter("u_detail_span", _radius * 100f / SphericalFbmNoise.WorldRadiusKm);
		BuildScreenSpace();
	}

	/// <summary>相机只喂 shader 参数（视口尺寸），几何与网格不动。</summary>
	public void UpdateCamera(Camera3D camera)
	{
		if (!_hasData || _shaderMat == null) return;
		var viewport = camera?.GetViewport();
		if (viewport != null) _shaderMat.SetShaderParameter("u_viewport", (Vector2)viewport.GetTexture().GetSize());
	}

	bool EnsureShaderMaterial()
	{
		if (_shaderMat != null) return true;
		if (!ShaderMaterialFactory.TryCreate(ShaderPath, "[RIVER]", out _shaderMat)) return false;
		_shaderMat.SetShaderParameter("u_viewport", new Vector2(1920f, 1080f));
		return true;
	}

	/// <summary>样条几何 + shader：宽度以 px 交给 shader 在屏幕空间展开 ⇒ 恒视觉宽度。</summary>
	void BuildScreenSpace()
	{
		var graph = _graph;
		float radius = _radius;
		var branch = new RibbonBuf();
		var main = new RibbonBuf();

		foreach (var ch in _paths)
		{
			var pts = ch.Points;
			if (pts.Length < 2) continue;
			int n = pts.Length;
			var cols = new Color[n];
			var widths = new float[n];
			var anchorWidths = new float[ch.Cells.Length];
			var anchorColors = new Color[ch.Cells.Length];
			for (int i = 0; i < ch.Cells.Length; i++)
			{
				int cell = ch.Cells[i];
				// 入水格不携带河道流量，沿用上游线宽和等级，透明度由入水比例控制。
				if (i > 0 && !_layerFacts.BiomeByCell[cell].HasValue) cell = ch.Cells[i - 1];
				double flow = DischargeAt(cell);
				anchorWidths[i] = RiverDisplayHierarchy.Width(_displayGrades[cell], flow);
				Color color = flow == 0 ? DryBedColor : SegColor(graph.NodeKind[cell]);
				anchorColors[i] = new Color(color.R, color.G, color.B, _displayGrades[cell] / 3f);
			}
			for (int i = 0; i < n; i++)
			{
				int start = ch.Segments[i], end = start + 1;
				float fraction = ch.Fractions[i];
				widths[i] = Mathf.Lerp(anchorWidths[start], anchorWidths[end], fraction);
				cols[i] = anchorColors[start].Lerp(anchorColors[end], fraction);
			}
			(ch.MainStem ? main : branch).AddPath(ch, widths, cols, radius,
				ch.MainStem ? SsLiftMain : SsLiftBranch,
				ch.MainStem ? DepthBiasMain : DepthBiasBranch);
		}

		// 已经接入水面的河口不再重复绘点，保留其余终点符号。
		var mouths = new List<Vector3>();
		var mouthN = new List<Vector3>();
		var mouthUv = new List<Vector2>();
		var mouthUv2 = new List<Vector2>();
		var mouthC = new List<Color>();
		foreach (int o in graph.Outlets)
		{
			if (o < 0 || o >= _dirs.Length) continue;
			int next = _layerFacts.Rivers.Downstream[o];
			if (next >= 0 && !_layerFacts.BiomeByCell[next].HasValue) continue;
			mouths.Add(_dirs[o] * (radius * SsLiftMouth));
			mouthN.Add(_dirs[o]);
			mouthUv.Add(Vector2.Zero);
			mouthUv2.Add(new Vector2(0f, DepthBiasMouth));
			Color color = DischargeAt(o) == 0 ? DryBedColor : MouthColor;
			mouthC.Add(new Color(color.R, color.G, color.B, _displayGrades[o] / 3f));
		}

		var mesh = new ArrayMesh();
		AddIndexedSurface(mesh, branch);
		AddIndexedSurface(mesh, main);
		if (mouths.Count > 0) AddPointsSurface(mesh, mouths, mouthN, mouthUv, mouthUv2, mouthC);

		Mesh = mesh;
		MaterialOverride = _shaderMat;
		Visible = true;
	}

	/// <summary>屏幕空间 ribbon 顶点缓冲：每个采样点 emit 两个同位置顶点，靠 UV.y = ∓1 在 shader 里展开。</summary>
	sealed class RibbonBuf
	{
		public readonly List<Vector3> V = new();
		public readonly List<Vector3> N = new();
		public readonly List<Vector2> Uv = new();
		public readonly List<Vector2> Uv2 = new();  // px 宽度走 UV2.x（COLOR.a 会被夹到 [0,1]）
		public readonly List<Color> C = new();
		public readonly List<int> I = new();

		public void AddPath(RiverDisplayPath path, float[] widths, Color[] color, float radius, float lift, float depthBias)
		{
			var pts = path.Points;
			int n = pts.Length;
			if (n < 2) return;
			float r = radius * lift;
			int baseIdx = V.Count;
			// 预分配：重烘时按 chain 逐条追加，不预留会反复翻倍重建
			V.EnsureCapacity(baseIdx + 2 * n);
			N.EnsureCapacity(baseIdx + 2 * n);
			Uv.EnsureCapacity(baseIdx + 2 * n);
			Uv2.EnsureCapacity(baseIdx + 2 * n);
			C.EnsureCapacity(baseIdx + 2 * n);
			I.EnsureCapacity(I.Count + 6 * (n - 1));
			for (int i = 0; i < n; i++)
			{
				var uv2 = new Vector2(widths[i], depthBias);
				var v = pts[i] * r;
				var side = path.Sides[i];
				float u = path.Water[i];
				var c = color[i]; // alpha 存归一化显示等级，宽度仍走 UV2。
				// UV2 = (目标 px 宽度, NDC 深度偏移)
				V.Add(v); N.Add(side); Uv.Add(new Vector2(u, -1f)); Uv2.Add(uv2); C.Add(c);
				V.Add(v); N.Add(side); Uv.Add(new Vector2(u, 1f)); Uv2.Add(uv2); C.Add(c);
			}
			SphericalRibbon.AppendQuadStrip(I, baseIdx, n);
		}
	}

	static void AddIndexedSurface(ArrayMesh mesh, RibbonBuf b)
	{
		if (b.I.Count == 0) return;
		using var arr = new Godot.Collections.Array();
		arr.Resize((int)Mesh.ArrayType.Max);
		arr[(int)Mesh.ArrayType.Vertex] = b.V.ToArray();
		arr[(int)Mesh.ArrayType.Normal] = b.N.ToArray();
		arr[(int)Mesh.ArrayType.TexUV] = b.Uv.ToArray();
		arr[(int)Mesh.ArrayType.TexUV2] = b.Uv2.ToArray();
		arr[(int)Mesh.ArrayType.Color] = b.C.ToArray();
		arr[(int)Mesh.ArrayType.Index] = b.I.ToArray();
		mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
	}

	static void AddPointsSurface(ArrayMesh mesh, List<Vector3> v, List<Vector3> n,
		List<Vector2> uv, List<Vector2> uv2, List<Color> c)
	{
		if (v.Count == 0) return;
		using var arr = new Godot.Collections.Array();
		arr.Resize((int)Mesh.ArrayType.Max);
		arr[(int)Mesh.ArrayType.Vertex] = v.ToArray();
		arr[(int)Mesh.ArrayType.Normal] = n.ToArray();
		arr[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
		arr[(int)Mesh.ArrayType.TexUV2] = uv2.ToArray();
		arr[(int)Mesh.ArrayType.Color] = c.ToArray();
		mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Points, arr);
	}

	// chain 化

	/// <summary>
	/// 把河网压成 polyline chain：在 source（入度 0）/ confluence（入度 ≥2）处断开，出口终止。
	/// 顺带做边去重：LineCells 是"每河源一条完整路径"，干流段被 N 条线共有；所有边灌进字典
	/// （每格下游唯一）⇒ 每条河流边恰好属于一条 chain，无重复几何。
	/// 汇流点同时是支流 chain 的尾和自己的头 ⇒ 支流末端自然延伸进干流；保留 LineCells 里的
	/// 亚阈值中间格 ⇒ 几何仍连续。
	/// </summary>
	public static List<int[]> BuildChains(RiverGeometry geo, RiverGraph graph, out int conflicts)
	{
		conflicts = 0;
		var res = new List<int[]>();
		if (geo == null || graph == null) return res;
		var kinds = graph.NodeKind;
		var up = graph.UpstreamCount;

		var nextOf = new Dictionary<int, int>();
		foreach (var cells in geo.LineCells)
			for (int k = 0; k + 1 < cells.Length; k++)
				TryAddEdge(nextOf, cells[k], cells[k + 1], ref conflicts);

		int n = kinds.Length;
		for (int h = 0; h < n; h++)
		{
			if (kinds[h] < 0) continue;                 // 非河流格
			if (up[h] == 1) continue;                   // 内部点：不可能是 chain 头
			var list = new List<int> { h };
			int cur = h;
			int guard = 0;
			while (guard++ <= n && nextOf.TryGetValue(cur, out var nx))
			{
				list.Add(nx);
				// nx 是汇流点 ⇒ 收尾（它自己也是下一条 chain 的头 ⇒ 重叠一格，正是汇流覆盖所需）
				if (kinds[nx] >= 0 && up[nx] != 1) break;
				cur = nx;
			}
			res.Add(list.ToArray());
		}
		return res;
	}

	/// <summary>
	/// successor map 加边：同一条边重复出现 ⇒ 正常去重（干流被多条 source→outlet 路径共有）；
	/// 同一上游出现不同下游 ⇒ 拓扑错误，计数暴露，绝不静默覆盖。
	/// 不能写 nextOf[from] = to 了事——那不是去重，是吞掉拓扑错误；冲突时保留首条（确定性）。
	/// 返回 true = 新加入了一条边。
	/// </summary>
	public static bool TryAddEdge(Dictionary<int, int> nextOf, int from, int to, ref int conflicts)
	{
		if (nextOf.TryGetValue(from, out var had))
		{
			if (had == to) return false;      // 同一条边 ⇒ 去重（正常）
			conflicts++;                      // 同一上游两个不同下游 ⇒ 拓扑错误，必须暴露
			return false;
		}
		nextOf[from] = to;
		return true;
	}

	double DischargeAt(int cell) => _layerFacts.Rivers.DischargeM3s(cell, _month);

	// 颜色

	static Color SegColor(int kind) => IsMainStem(kind) ? TrunkColor : TributaryColor;

	static bool IsMainStem(int kind) =>
		kind == (int)RiverGraph.RiverNodeKind.Trunk ||
		kind == (int)RiverGraph.RiverNodeKind.Confluence ||
		kind == (int)RiverGraph.RiverNodeKind.Outlet;
}
