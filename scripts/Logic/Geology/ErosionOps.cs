using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 山体的分形细化 + 虚拟侵蚀算子：把 <see cref="HighlandOps"/> 合成的构造抬升刻成脊谷相间的山系。
/// 两步顺序不能反：必须先细化再排水——光滑面上先排水只会退化成规则径向纹，出不来树枝状沟谷。
/// 细化取中心化普通 fBm（按均值归位 ⇒ 只改形状不改平均幅度），陡坡按坡度分位抑制幅度；
/// 不可换 ridged：其脊落在 Perlin 零等值面上，一格 26.1 km 时会沿六边形格轴混叠成条纹。
/// 虚拟侵蚀不做物理量纲（不要改成 dt / K / m 迭代的隐式解）：每步按当前汇水量与坡度直接切一刀，
/// 只要形状不求量级可比；坡度取逐跳落差并按自身分位归一，故不必换算物理坡度。
/// 只作用在构造抬升上（不碰陆面基底 ⇒ 海岸线不动），单步下切恒 ≤ <see cref="TerrainSpec.ErosionMaxCutFraction"/> × 当前抬升 ⇒ 抬升恒 ≥ 0。
/// 沉积沿排水路径把物质搬给更低的邻格（含洋壳格）⇒ 洋壳格不保证为 0，调用方只应读陆壳格。
/// </summary>
public static class ErosionOps
{
	// 分形细化的纹理尺度（形状常量，不进 TerrainSpec）：508 km ≈ 11 倍邻格中心距（46.5 km）。
	// 细化只负责把山带打散成几个山块，一格一格的脊谷交给侵蚀去刻。
	const float DetailWavelengthKm = 508f;

	/// <summary>最多叠几层。实际层数还要被采样极限截断（见 <see cref="MinDetailCellRatio"/>）。</summary>
	const int DetailOctaves = 4;

	/// <summary>能真实采到的最短波长（倍邻格中心距）：nearest 逐格取色下，一个波长至少要跨
	/// 3 格才成形；降到 2 格附近与六边形格轴共振、混叠成沿格轴的长条 ⇒ 更细的倍频层直接不叠。</summary>
	const double MinDetailCellRatio = 3.0;

	/// <summary>坡度的参考分位（逐跳落差的分位）——用它归一坡度 ⇒ 与高度口径无关，换尺度不用重调。</summary>
	const double SlopeRefQuantile = 0.90;

	/// <summary>细化抑制的低 / 高分位：低分位以下不抑制，高分位以上压到最狠。</summary>
	const double DetailSlopeLowQuantile = 0.65;
	const double DetailSlopeHighQuantile = 0.95;

	/// <summary>沉积的落差尺度（m）：落差远小于它时沉积比例低，落差大时接近沉积上限。</summary>
	const float DepositScaleM = 20f;

	/// <summary>热力侵蚀每步的松弛系数（每次只搬走超出休止角那部分的一小截）。</summary>
	const float TalusRelax = 0.4f;

	/// <summary>热力侵蚀的休止角分位（逐跳落差的分位）：只搬走比它更陡的边。</summary>
	const double TalusQuantile = 0.99;

	/// <summary>热力侵蚀的总遍数（在所有水力侵蚀步之后做）。</summary>
	const int TalusPasses = 2;

	/// <summary>汇流量归一的分位：用 P99(A) 而不是 A_max（多流向把水摊开后，几乎没有格接近 A_max）。</summary>
	const double AccumRefQuantile = 0.99;

	/// <summary>多流向的落差权重指数（正整数）：越大越集中到最陡的几条下游（4 ≈ 限指数多流向）。</summary>
	const int FlowConcentration = 4;

	/// <summary>细化 + 虚拟侵蚀，返回新数组（陆壳格经细化 / 下切 / 沉积后的构造抬升）。
	/// 沉积会沿排水路径把物质搬给更低的邻格（含洋壳格）⇒ 洋壳格不保证为 0；调用方只应读陆壳格。</summary>
	/// <param name="reliefM">逐格构造抬升（山带 + 老山 + 丘陵；≥ 0）。</param>
	public static float[] Build(Ball ball, int seed, TerrainSpec spec, bool[] continental, float[] reliefM)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (spec == null) throw new ArgumentNullException(nameof(spec));
		if (continental == null) throw new ArgumentNullException(nameof(continental));
		if (reliefM == null) throw new ArgumentNullException(nameof(reliefM));

		int n = ball.CellDirs.Length;
		if (continental.Length != n)
			throw new ArgumentException($"陆壳掩码长度 {continental.Length} ≠ 格数 {n}", nameof(continental));
		if (reliefM.Length != n)
			throw new ArgumentException($"抬升数组长度 {reliefM.Length} ≠ 格数 {n}", nameof(reliefM));

		var slope = new float[n];
		var active = Enumerable.Range(0, n).Where(i => continental[i] && reliefM[i] > 0f).ToArray();
		if (active.Length == 0) return new float[n];
		var samples = new QuantileSample(active.Length);
		var height = RefineMountains(ball, seed, spec, reliefM, slope, active, samples);

		// 虚拟侵蚀
		int steps = Math.Max(0, spec.ErosionSteps);
		if (steps == 0) return height;
		float depth = Math.Max(0f, spec.ErosionDepthM);
		float exponent = Math.Max(0f, spec.ErosionExponent);
		float capFraction = Math.Clamp(spec.ErosionMaxCutFraction, 0f, 1f);
		float deposition = Math.Clamp(spec.ErosionDeposition, 0f, 0.45f);

		// 缓冲归本次生成所有。每轮重算排水顺序，保留同高格子的入队顺序。
		var drainage = new PriorityFlood(ball);
		var sequence = new int[n];
		var filled = new float[n];
		var accum = new float[n];
		var cut = deposition > 0f ? new float[n] : null;
		var sediment = deposition > 0f ? new float[n] : null;
		for (int step = 0; step < steps; step++)
		{
			// 填洼（改副本，绝不回写）——保证每格都有下游；同时拿到升序弹出序
			Array.Copy(height, filled, n);
			int length = drainage.Fill(filled, 0, BasinSpillSurface.DescentEpsilonM, order: sequence);
			if (length == 0) break;
			var order = sequence.AsSpan(0, length);

			// 逆着弹出序走 = 高程降序 = 拓扑序（下游格恒排在更后），一次遍历即可累积。
			// 多流向（按落差权重分摊）而非单流向：单流向会让汇流量场成为一排竖条、切出平行长沟；
			// 多流向让 A 连续，谷网才分叉。
			AccumulateMultiFlow(ball, filled, order, active, accum, slope);
			samples.Collect(accum, active, positiveOnly: true);
			float aRef = samples.At(AccumRefQuantile);
			if (!(aRef > 0f)) break;

			// 逐跳落差（读填洼后的面：每格都有下游 ⇒ 落差恒 > 0），按其分位归一
			samples.Collect(slope, active, positiveOnly: true);
			float slopeRef = samples.At(SlopeRefQuantile);
			if (!(slopeRef > 0f)) break;

			// 下切：汇水量越大、坡越陡 ⇒ 切得越深；上界 = 当前抬升的一档比例（防削穿）
			BackgroundParallelism.ForEachIndex(active.Length, k =>
			{
				int i = active[k];
				float aRel = MathF.Min(1f, accum[i] / aRef);
				float flow = MathF.Pow(aRel, exponent);
				float slopeF = MathF.Min(1f, slope[i] / slopeRef);
				float c = depth * flow * slopeF;
				float cap = capFraction * height[i];
				if (c > cap) c = cap;
				if (cut != null) cut[i] = c > 0f ? c : 0f;
				if (c > 0f) height[i] -= c;
			});

			// 沉积必须在下切之后（它读本步的 cut），并沿与汇流累积同一套排水路径。
			if (sediment != null) Deposit(ball, filled, order, cut, deposition, height, sediment);
		}

		// 热力侵蚀：把超过休止角的陡边削缓（只搬最陡的那条边）。
		MeasureSlope(ball, height, active, slope);
		samples.Collect(slope, active, positiveOnly: true);
		float talusDrop = samples.At(TalusQuantile);
		if (talusDrop > 0f)
			for (int pass = 0; pass < TalusPasses; pass++)
				Thermal(ball, height, active, talusDrop, sequence, filled);

		return height;
	}

	// 细化前先测坡度。噪声乘数按均值归一，同一缓冲随后写入各格的实际抬升。
	static float[] RefineMountains(Ball ball, int seed, TerrainSpec spec, float[] relief,
		float[] slope, int[] active, QuantileSample samples)
	{
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		MeasureSlope(ball, relief, active, slope, MathF.Max(spacing, 1e-3f));
		samples.Collect(slope, active, positiveOnly: true);
		var (low, high) = samples.Range(DetailSlopeLowQuantile, DetailSlopeHighQuantile);
		float suppression = Math.Clamp(spec.MountainDetailSuppression, 0f, 0.9f);
		int octaves = NoiseSampling.ClampOctaves(DetailOctaves, DetailWavelengthKm, MinDetailCellRatio * spacing);
		var detail = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_MountainDetail),
			DetailWavelengthKm, octaves);

		var height = new float[relief.Length];
		double sum = 0;
		foreach (int i in active)
		{
			float factor = suppression > 0f && high > low
				? 1f / (1f + suppression * MathOps.Smoothstep(low, high, slope[i])) : 1f;
			height[i] = 1f + spec.MountainDetailAmount * detail.Sample(ball.CellDirs[i]) * factor;
			sum += height[i];
		}
		float mean = (float)(sum / active.Length);
		if (!(mean > 0f)) mean = 1f;
		BackgroundParallelism.ForEachIndex(active.Length, k =>
		{
			int i = active[k];
			height[i] = height[i] > 0f ? relief[i] * height[i] / mean : 0f;
		});
		return height;
	}

	/// <summary>多流向汇流累积：逆着升序弹出序走 = 高程降序 = 拓扑序，一次遍历即可。</summary>
	static void AccumulateMultiFlow(Ball ball, float[] filled, ReadOnlySpan<int> order, int[] active,
		float[] accum, float[] slope)
	{
		Array.Clear(accum);
		foreach (int i in active) accum[i] = 1f;

		for (int k = order.Length - 1; k >= 0; k--)
		{
			int i = order[k];
			float a = accum[i];
			if (!(a > 0f)) continue;

			float sumWeight = 0f, maxDrop = 0f;
			foreach (int j in ball.CellNeighbors[i])
			{
				float drop = filled[i] - filled[j];
				if (drop <= 0f) continue;
				maxDrop = MathF.Max(maxDrop, drop);
				sumWeight += FlowWeight(drop);
			}
			slope[i] = maxDrop;
			if (!(sumWeight > 0f)) continue;

			float share = a / sumWeight;
			foreach (int j in ball.CellNeighbors[i])
			{
				float drop = filled[i] - filled[j];
				if (drop > 0f) accum[j] += FlowWeight(drop) * share;
			}
		}
	}

	/// <summary>逐格到更低邻居的最大逐跳落差（m；填洼后每格都有下游 ⇒ 恒 &gt; 0）。</summary>
	static void MeasureSlope(Ball ball, float[] filled, int[] active, float[] slope, float spacing = 1f)
	{
		BackgroundParallelism.ForEachIndex(active.Length, k =>
		{
			int i = active[k];
			float best = 0f;
			foreach (int j in ball.CellNeighbors[i])
			{
				float drop = filled[i] - filled[j];
				if (drop > best) best = drop;
			}
			slope[i] = best / spacing;
		});
	}

	/// <summary>沉积：按拓扑序（高程降序）把每格的下切量 + 上游来沙按落差分摊给下游，在下游格沉积。
	/// 沉积量 ∝ <c>1 − exp(−drop / depScale)</c>；剩余泥沙继续往下游走。</summary>
	static void Deposit(Ball ball, float[] filled, ReadOnlySpan<int> order, float[] cut, float deposition,
		float[] height, float[] sediment)
	{
		Array.Clear(sediment);
		for (int k = order.Length - 1; k >= 0; k--)
		{
			int i = order[k];
			float s = cut[i] + sediment[i];
			if (!(s > 0f)) continue;

			float sumDrop = 0f;
			foreach (int j in ball.CellNeighbors[i])
			{
				float drop = filled[i] - filled[j];
				if (drop > 0f) sumDrop += drop;
			}
			if (!(sumDrop > 0f)) continue;

			float share = s / sumDrop;
			foreach (int j in ball.CellNeighbors[i])
			{
				float drop = filled[i] - filled[j];
				if (!(drop > 0f)) continue;
				float branch = share * drop;
				float deposit = branch * deposition * (1f - MathF.Exp(-drop / DepositScaleM));
				if (deposit > 0f) height[j] += deposit;
				sediment[j] += branch - deposit;
			}
		}
	}

	/// <summary>热力侵蚀：每格把最陡一条边上超出休止角（<paramref name="talusDrop"/>）的物质搬给该低邻居。
	/// 先算「目标 + 搬运量」，再按邻居反查收到多少（双缓冲 ⇒ 与线程调度无关）。</summary>
	static void Thermal(Ball ball, float[] height, int[] active, float talusDrop, int[] target, float[] move)
	{
		int n = height.Length;
		Array.Fill(target, -1);
		Array.Clear(move);

		BackgroundParallelism.ForEachIndex(active.Length, k =>
		{
			int i = active[k];
			float h = height[i];
			float best = talusDrop;
			int bestJ = -1;
			foreach (int j in ball.CellNeighbors[i])
			{
				float drop = h - height[j];
				if (drop > best)
				{
					best = drop;
					bestJ = j;
				}
			}
			if (bestJ < 0) return;
			target[i] = bestJ;
			move[i] = 0.5f * (best - talusDrop) * TalusRelax;
		});

		BackgroundParallelism.ForEachIndex(n, i =>
		{
			float incoming = 0f;
			foreach (int j in ball.CellNeighbors[i])
				if (target[j] == i) incoming += move[j];
			float v = height[i] + (incoming - move[i]);
			height[i] = v > 0f ? v : 0f;
		});
	}

	/// <summary>多流向的落差权重（<c>落差^FlowConcentration</c>）：把水集中到最陡的下游，汇流量才拉得开。</summary>
	static float FlowWeight(float drop)
	{
		float weight = 1f;
		for (int k = 0; k < FlowConcentration; k++) weight *= drop;
		return weight;
	}
}
