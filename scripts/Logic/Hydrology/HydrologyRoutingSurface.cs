using System;
using System.Collections.Generic;
using World.H3Grid;    // Ball（H3 球壳数据层）

namespace World.Logic;

// 水文路由表面：填洼是水文计算的派生预处理，不是世界地形被"填平"。
//   FinalHeight（Terrain.HeightM）→ 地貌 / 渲染 / 判读，以及 LakeState 的原始洼地语义
//   本类产出的路由高度 → FlowDirection / BasinGraph / FlowAccum
// 一旦直接改 FinalHeight，就会把"这里存在内流盆地"从世界事实里抹掉，破坏 LakeState 语义。
// 实测依据：res4 有 3,765 个闭合洼地把陆地切碎、攒不到阈值出不了河；补填洼后 res3/res4 达阈值面积比 13.8× → 2.43×。
// DepressionCount / FillDepthM 始终基于原始高度计算，与开关无关——填洼不得抹掉内流语义。
// 不要把"所有 depression 都该填平"写进模型：真实世界存在长期封闭的内流盆地。
public sealed class HydrologyRoutingSurface
{
	/// <summary>生产默认启用 priority-flood 填洼（反事实验收：res3/res4 达阈值面积比 13.8× → 2.43×，
	/// LakeState 湖数 / 面积 / 体积不变：3,671 / 1,333 万 km² / 91,662 km³）。
	/// <para>演化使用此默认值。静态地表已在生成时疏通浅洼，显式传 <c>useFill: false</c> 保留内流终点。</para></summary>
	public static bool DefaultUseDepressionFill { get; set; } = true;

	/// <summary>本次实际是否启用填洼（记录事实，便于诊断与 A/B）。</summary>
	public bool UsedFill { get; private set; }

	/// <summary>水文路由高度（m）：供水文计算（FlowDirection / BasinGraph / FlowAccum）使用。
	/// 关闭时与源高度逐点相同，开启时为 priority-flood 填洼后的表面。</summary>
	public float[] RoutingHeightM { get; private set; } = Array.Empty<float>();

	/// <summary>每格被抬升的高度（m；0 = 未被填），始终基于原始高度计算，与开关无关。
	/// 用途：让 LakeState / 判读层仍能识别"这里原本是洼地"，不被填洼抹掉。</summary>
	public float[] FillDepthM { get; private set; } = Array.Empty<float>();

	/// <summary>原始高度上的闭合洼地数（无严格更低邻居的陆格），与开关无关——
	/// 即使填洼后汇流侧 <c>SinkCount = 0</c>，这里仍报告真实洼地数。</summary>
	public int DepressionCount { get; private set; }

	/// <summary>最大填洼深度（m；诊断用：量级异常说明预处理可能过激）。</summary>
	public double MaxFillDepthM { get; private set; }

	/// <summary>被抬升的陆格数（>0 的 `FillDepthM` 格数）。</summary>
	public int FilledCellCount { get; private set; }

	/// <summary>填洼时为保证严格下降注入的微小梯度（m）。</summary>
	public const float DescentEpsilonM = 1e-3f;

	/// <summary>从已保存的路由结果装配：逐字段原样赋值，不重跑 priority-flood、不重推诊断计数。</summary>
	internal static HydrologyRoutingSurface FromSaved(bool usedFill, float[] routingHeightM, float[] fillDepthM,
		int depressionCount, double maxFillDepthM, int filledCellCount)
	{
		int n = SavedCount(routingHeightM, nameof(routingHeightM));
		return new HydrologyRoutingSurface
		{
			UsedFill = usedFill,
			RoutingHeightM = SavedCopy(routingHeightM, n, nameof(routingHeightM)),
			FillDepthM = SavedCopy(fillDepthM, n, nameof(fillDepthM)),
			DepressionCount = depressionCount,
			MaxFillDepthM = maxFillDepthM,
			FilledCellCount = filledCellCount,
		};
	}

	static int SavedCount(Array values, string name)
		=> values?.Length ?? throw new ArgumentNullException(name);

	static T[] SavedCopy<T>(T[] values, int length, string name)
	{
		if (values == null) throw new ArgumentNullException(name);
		if (values.Length != length)
			throw new ArgumentException($"{name} 长度 {values.Length} ≠ {length}", name);
		return (T[])values.Clone();
	}

	public void Generate(Ball ball, float[] rawHeightM, float seaLevelM, bool? useFill = null)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (rawHeightM == null) throw new ArgumentNullException(nameof(rawHeightM));
		int n = ball.CellDirs.Length;
		if (rawHeightM.Length != n)
			throw new ArgumentException($"高度数组长度 {rawHeightM.Length} ≠ 格数 {n}", nameof(rawHeightM));

		bool fill = useFill ?? DefaultUseDepressionFill;
		UsedFill = fill;

		// 洼地检测：始终读原始高度，与开关无关（填洼不得抹掉这个事实）
		DepressionCount = 0;
		for (int i = 0; i < n; i++)
		{
			if (rawHeightM[i] <= seaLevelM) continue;              // 海格不算洼地
			bool hasLower = false;
			foreach (int j in ball.CellNeighbors[i])
				if (rawHeightM[j] < rawHeightM[i]) { hasLower = true; break; }
			if (!hasLower) DepressionCount++;
		}

		if (!fill)
		{
			// 保留原始河床，路由数据与调用方的高度数组独立。
			RoutingHeightM = (float[])rawHeightM.Clone();
			FillDepthM = new float[n];
			MaxFillDepthM = 0;
			FilledCellCount = 0;
			return;
		}

		var h = (float[])rawHeightM.Clone();
		PriorityFloodFill(ball, h, seaLevelM);
		RoutingHeightM = h;

		FillDepthM = new float[n];
		FilledCellCount = 0;
		double maxFill = 0;
		for (int i = 0; i < n; i++)
		{
			float d = h[i] - rawHeightM[i];
			FillDepthM[i] = d;
			if (d > DescentEpsilonM) { FilledCellCount++; if (d > maxFill) maxFill = d; }
		}
		MaxFillDepthM = maxFill;
	}

	/// <summary>在调用方的高度副本上按高程升序扩展，遇到洼地时保留微小的排水坡度。
	/// 默认从海岸开始，静态地貌还可指定内流盆底作为终点。</summary>
	internal static void PriorityFloodFill(Ball ball, float[] h, float seaLevelM, bool[] inlandTerminals = null)
	{
		int n = h.Length;
		var visited = new bool[n];
		var pq = new PriorityQueue<int, float>();
		for (int i = 0; i < n; i++) visited[i] = h[i] <= seaLevelM || inlandTerminals?[i] == true;
		// 只把与未访问区域相邻的出口加入队列。
		for (int i = 0; i < n; i++)
		{
			if (!visited[i]) continue;
			foreach (int neighbor in ball.CellNeighbors[i])
			{
				if ((uint)neighbor >= (uint)n || visited[neighbor]) continue;
				pq.Enqueue(i, h[i]);
				break;
			}
		}

		while (pq.Count > 0)
		{
			int c = pq.Dequeue();
			foreach (int nb in ball.CellNeighbors[c])
			{
				if (nb < 0 || nb >= n || visited[nb]) continue;
				visited[nb] = true;
				if (h[nb] <= h[c]) h[nb] = h[c] + DescentEpsilonM;
				pq.Enqueue(nb, h[nb]);
			}
		}
	}
}
