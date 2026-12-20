using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

internal sealed record RiverMeshData(RiverLineGeometry Geometry, int Month,
	RibbonMeshData Branches, RibbonMeshData Main, RibbonMeshData Mouths);

/// <summary>河网样条与等级固定在世界快照上。换月只按流量重算颜色和线宽并打包顶点。</summary>
internal sealed class RiverLineGeometry
{
	// 几何完全贴地（lift = 1.0）：物理抬升在掠射角下换算成大横向位移，1.0040 实测近景中位 55px。
	const float SsLiftBranch = 1.0f;
	const float SsLiftMain = 1.0f;
	const float SsLiftMouth = 1.0f;
	// bias 量级由实测扫参确定（墨水判据，res4，目标宽 3.08px）：1e-4 起饱和
	// （与 1e-3 一致 ⇒ 再大无收益，也不会让背面河线穿透）。解析式估算严重偏小，别再按理论调。
	const float DepthBiasBranch = 1.0e-4f;
	const float DepthBiasMain = 2.0e-4f;     // 更大 ⇒ 覆盖支流末端
	const float DepthBiasMouth = 3.0e-4f;

	static readonly Color TrunkColor = new(0.047f, 0.22f, 0.30f);
	static readonly Color TributaryColor = new(0.093f, 0.29f, 0.37f);
	static readonly Color DryBedColor = new(0.48f, 0.46f, 0.40f);
	static readonly Color MouthColor = new(0.20f, 0.62f, 0.60f);

	internal WorldFacts Facts { get; }
	internal int Conflicts { get; }
	readonly int[] _displayGrades;
	readonly RiverDisplayPath[] _paths;

	internal RiverLineGeometry(WorldFacts facts, CancellationToken token)
	{
		Facts = facts;
		token.ThrowIfCancellationRequested();
		var chains = BuildChains(facts.RiverLines, facts.RiverTopology, token, out int conflicts);
		Conflicts = conflicts;
		_paths = new RiverDisplayPath[chains.Count];
		var options = new ParallelOptions
		{
			CancellationToken = token,
			MaxDegreeOfParallelism = Math.Max(1, System.Environment.ProcessorCount - 1)
		};
		Parallel.For(0, chains.Count, options, i => _paths[i] = new RiverDisplayPath(facts, chains[i]));
		_displayGrades = RiverDisplayHierarchy.Build(facts.Rivers);
	}

	internal RiverMeshData PrepareMonth(int month, CancellationToken token)
	{
		var graph = Facts.RiverTopology;
		var dirs = Facts.Ball.CellDirs;
		float radius = Facts.Ball.Radius;
		double DischargeAt(int cell) => Facts.Rivers.DischargeM3s(cell, month);
		var branch = new RibbonBuf();
		var main = new RibbonBuf();

		foreach (var ch in _paths)
		{
			token.ThrowIfCancellationRequested();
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
				if (i > 0 && !Facts.BiomeByCell[cell].HasValue) cell = ch.Cells[i - 1];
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
			if (o < 0 || o >= dirs.Length) continue;
			int next = Facts.Rivers.Downstream[o];
			if (next >= 0 && !Facts.BiomeByCell[next].HasValue) continue;
			mouths.Add(dirs[o] * (radius * SsLiftMouth));
			mouthN.Add(dirs[o]);
			mouthUv.Add(Vector2.Zero);
			mouthUv2.Add(new Vector2(0f, DepthBiasMouth));
			Color color = DischargeAt(o) == 0 ? DryBedColor : MouthColor;
			mouthC.Add(new Color(color.R, color.G, color.B, _displayGrades[o] / 3f));
		}

		token.ThrowIfCancellationRequested();
		var outlets = new RibbonMeshData(mouths.ToArray(), mouthN.ToArray(), mouthUv.ToArray(), mouthUv2.ToArray(), mouthC.ToArray(), null);
		return new RiverMeshData(this, month, branch.ToMeshData(), main.ToMeshData(), outlets);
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

		public RibbonMeshData ToMeshData() => new(V.ToArray(), N.ToArray(), Uv.ToArray(), Uv2.ToArray(), C.ToArray(), I.ToArray());
	}

	// chain 化

	/// <summary>
	/// 把河网压成 polyline chain：在 source（入度 0）/ confluence（入度 ≥2）处断开，出口终止。
	/// 顺带做边去重：LineCells 是"每河源一条完整路径"，干流段被 N 条线共有；所有边灌进字典
	/// （每格下游唯一）⇒ 每条河流边恰好属于一条 chain，无重复几何。
	/// 汇流点同时是支流 chain 的尾和自己的头 ⇒ 支流末端自然延伸进干流；保留 LineCells 里的
	/// 亚阈值中间格 ⇒ 几何仍连续。
	/// </summary>
	static List<int[]> BuildChains(RiverGeometry geo, RiverGraph graph, CancellationToken token, out int conflicts)
	{
		conflicts = 0;
		var res = new List<int[]>();
		if (geo == null || graph == null) return res;
		var kinds = graph.NodeKind;
		var up = graph.UpstreamCount;

		var nextOf = new Dictionary<int, int>();
		foreach (var cells in geo.LineCells)
		{
			token.ThrowIfCancellationRequested();
			for (int k = 0; k + 1 < cells.Length; k++)
				TryAddEdge(nextOf, cells[k], cells[k + 1], ref conflicts);
		}

		int n = kinds.Length;
		for (int h = 0; h < n; h++)
		{
			if ((h & 1023) == 0) token.ThrowIfCancellationRequested();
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
	static bool TryAddEdge(Dictionary<int, int> nextOf, int from, int to, ref int conflicts)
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

	// 颜色

	static Color SegColor(int kind) => IsMainStem(kind) ? TrunkColor : TributaryColor;

	static bool IsMainStem(int kind) =>
		kind == (int)RiverGraph.RiverNodeKind.Trunk ||
		kind == (int)RiverGraph.RiverNodeKind.Confluence ||
		kind == (int)RiverGraph.RiverNodeKind.Outlet;
}
