using System;
using System.Runtime.CompilerServices;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 气压场（两项叠加）：纬向气压带 + 逐格热力响应（粗层 650 km 卷积）。只产状态，不认识风：风是它的响应。
/// <code>
/// p(φ,λ) = p_background(φ,m)                连续环流背景（地球标定；季移在两极收束）
///        − α · G_650[(T_sl − T_ref(φ,m)) · eff(φ)]  逐格热力（暖降压、冷升压）
/// </code>
/// <para>T_ref 是当月海陆全部格子的同纬参考均温，不扣除全年平均，保留长期区域冷热差异。
/// 背景气压带代表未显式模拟的大尺度环流作用，不由当地温度推导。</para>
/// <para>静态部分（热力平滑核 / 纬度查表）在 <see cref="Create"/> 一次算好；用法：
/// <c>PressureFieldModel.Create(grid, spec, coarse)</c> → <c>BuildMonth(seaLevelC[m], declinationRad[m], pressureMonthly[m])</c>。</para>
/// </summary>
public sealed class PressureFieldModel
{
	sealed record Upsampler(int[] Start, int[] Index, float[] Weight);
	static readonly ConditionalWeakTable<CoarseLayer, ConditionalWeakTable<Godot.Vector3[], Upsampler>> Upsamplers = new();

	// 同一球壳反复发布地表时，卷积只依赖粗网格和尺度。每份网格保留最近一个平滑尺度。
	static readonly ConditionalWeakTable<CoarseLayer, KernelCache> Kernels = new();

	sealed class KernelCache
	{
		float _thermalKm;
		CoarseKernel _thermalKernel;

		public CoarseKernel Get(CoarseLayer coarse, float thermalKm)
		{
			lock (this)
			{
				if (_thermalKernel == null || _thermalKm != thermalKm)
				{
					_thermalKernel = CoarseKernel.Build(coarse, thermalKm, KernelRadiusHops(thermalKm, coarse.NeighborKm));
					_thermalKm = thermalKm;
				}
				return _thermalKernel;
			}
		}
	}

	internal sealed class Workspace(int cells, int coarseCells, int bands)
	{
		public readonly float[] CoarseSum = new float[coarseCells];
		public readonly float[] CoarseAnomaly = new float[coarseCells];
		public readonly float[] CoarseSmooth = new float[coarseCells];
		public readonly float[] Anomaly = new float[cells];
		public readonly float[] Buffer = new float[cells];
		public readonly double[] BandSum = new double[bands];
		public readonly float[] BandMean = new float[bands];
	}

	/// <summary>上采样后的收尾平滑遍数：抹掉粗层父格边界在细层留下的六边形台阶。</summary>
	const int UpsampleSmoothPasses = 2;

	readonly ClimateGrid _grid;
	readonly CoarseLayer _coarse;
	readonly CoarseKernel _thermalKernel;

	readonly float[] _latDeg;
	readonly float[] _latRad;
	readonly int[] _bucket;
	readonly float[] _thermalGain;      // α · eff(|lat|)

	readonly int[] _coarseCount;
	readonly int[] _interpStart;
	readonly int[] _interpIndex;
	readonly float[] _interpWeight;
	readonly int[] _bandCount;
	Workspace _workspace;
	readonly float _beltShiftFactor;

	PressureFieldModel(ClimateGrid grid, ClimateSpec spec, CoarseLayer coarse)
	{
		_grid = grid;
		_coarse = coarse;

		int n = grid.Count;
		int buckets = Math.Max(1, spec.LatitudeBuckets);

		_latDeg = new float[n];
		_latRad = new float[n];
		_bucket = new int[n];
		for (int i = 0; i < n; i++)
		{
			_latDeg[i] = grid.LatDeg(i);
			_latRad[i] = grid.LatRad(i);
			_bucket[i] = LatitudeBands.BucketOf(_latDeg[i], buckets);
		}

		_thermalGain = new float[n];
		for (int i = 0; i < n; i++)
			_thermalGain[i] = spec.PressureThermalGain * LatitudeClosure(_latDeg[i]);

		_thermalKernel = Kernels.GetOrCreateValue(coarse).Get(coarse, spec.PressureThermalSmoothKm);

		var upsampler = coarse.Count == n ? BuildUpsampler(grid, coarse)
			: Upsamplers.GetOrCreateValue(coarse).GetValue(grid.Dirs, _ => BuildUpsampler(grid, coarse));
		_interpStart = upsampler.Start;
		_interpIndex = upsampler.Index;
		_interpWeight = upsampler.Weight;

		_coarseCount = new int[coarse.Count];
		for (int i = 0; i < n; i++) _coarseCount[coarse.CoarseOfCell[i]]++;
		_bandCount = new int[buckets];
		for (int i = 0; i < n; i++) _bandCount[_bucket[i]]++;
		_beltShiftFactor = spec.PressureBeltShiftFactor;
	}

	/// <summary>建模型（含热力平滑核与纬度查表）。热力响应只依赖当月温度。</summary>
	public static PressureFieldModel Create(ClimateGrid grid, ClimateSpec spec, CoarseLayer coarse)
	{
		if (grid == null) throw new ArgumentNullException(nameof(grid));
		if (spec == null) throw new ArgumentNullException(nameof(spec));
		if (coarse == null) throw new ArgumentNullException(nameof(coarse));
		return new PressureFieldModel(grid, spec, coarse);
	}

	/// <summary>最近一次 <see cref="BuildMonth"/> 的背景热带低压带中心纬度（度；诊断用）。</summary>
	public float LastBeltShiftDeg { get; private set; }

	/// <summary>算一个月的气压（hPa，绝对量）。<paramref name="declinationRad"/> = 该月太阳赤纬。</summary>
	public void BuildMonth(float[] seaLevelC, float declinationRad, float[] destinationHpa)
		=> LastBeltShiftDeg = BuildMonth(seaLevelC, declinationRad, destinationHpa, _workspace ??= CreateWorkspace());

	internal Workspace CreateWorkspace() => new(_grid.Count, _coarse.Count, _bandCount.Length);

	internal float BuildMonth(float[] seaLevelC, float declinationRad, float[] destinationHpa, Workspace work,
		float[] temperatureAnomalyOverrideC = null, float[] zonalHpa = null)
	{
		if (seaLevelC == null) throw new ArgumentNullException(nameof(seaLevelC));
		if (destinationHpa == null) throw new ArgumentNullException(nameof(destinationHpa));
		int n = _grid.Count;
		if (seaLevelC.Length != n) throw new ArgumentException("温度场与格数不一致", nameof(seaLevelC));
		if (destinationHpa.Length != n) throw new ArgumentException("目标场与格数不一致", nameof(destinationHpa));
		if (temperatureAnomalyOverrideC != null && temperatureAnomalyOverrideC.Length != n)
			throw new ArgumentException("温度异常场与格数不一致", nameof(temperatureAnomalyOverrideC));
		if (zonalHpa != null && zonalHpa.Length != n)
			throw new ArgumentException("纬向气压场与格数不一致", nameof(zonalHpa));

		BuildLatitudeReference(seaLevelC, work);

		// ① 逐格相对同纬参考的温差：暖格减压、冷格加压，海陆使用同一符号。
		//    不扣除全年平均，也不按距海距离再次加权；区域冷热差异由温度输入表达。
		Array.Clear(work.CoarseSum);
		for (int i = 0; i < n; i++)
		{
			float temperatureAnomaly = temperatureAnomalyOverrideC != null
				? temperatureAnomalyOverrideC[i]
				: seaLevelC[i] - InterpolateBand(work.BandMean, _latDeg[i]);
			float anomaly = temperatureAnomaly * _thermalGain[i];
			work.CoarseSum[_coarse.CoarseOfCell[i]] += anomaly;
		}

		for (int c = 0; c < _coarse.Count; c++)
			work.CoarseAnomaly[c] = _coarseCount[c] > 0 ? work.CoarseSum[c] / _coarseCount[c] : 0f;

		// ② 粗层卷积（固定核、单遍）→ 距离加权上采样 → 细层收尾平滑
		_thermalKernel.Convolve(work.CoarseAnomaly, work.CoarseSmooth);
		for (int i = 0; i < n; i++)
		{
			float value = 0f;
			int end = _interpStart[i + 1];
			for (int k = _interpStart[i]; k < end; k++)
				value += _interpWeight[k] * work.CoarseSmooth[_interpIndex[k]];
			work.Anomaly[i] = value;
		}
		SmoothFine(work.Anomaly, work.Buffer);

		// ③ 两项叠加：连续行星背景 − 热力异常；背景的季移在极区平滑收束。
		var background = new PlanetaryPressureBackground(declinationRad * (double)_beltShiftFactor);
		for (int i = 0; i < n; i++)
		{
			float zonal = (float)background.EvaluateHpa(_latRad[i]);
			destinationHpa[i] = zonal - work.Anomaly[i];
			if (zonalHpa != null) zonalHpa[i] = zonal;
		}
		return (float)background.TropicalTroughLatitudeDeg;
	}

	/// <summary>紧支撑加权上采样：候选集 = 父格的 2 环邻域，权重只看距离、在 R 处归零。
	/// 紧支撑核在 R 处权重与导数都为 0，候选集随父格切换变化时权重仍连续，插值面因此连续；
	/// 换成"父格 + 一邻域"的高斯 / Shepard 权重，粗层边界会留下 0.2 hPa 级的值跳变，被风场放大成环状条纹。</summary>
	static Upsampler BuildUpsampler(ClimateGrid grid, CoarseLayer coarse)
	{
		int n = grid.Count;
		var start = new int[n + 1];
		var index = new System.Collections.Generic.List<int>(n * 8);
		var weight = new System.Collections.Generic.List<float>(n * 8);

		// 恒等层（合成网格 / 小世界）：没有跨分辨率重建，保持逐格原值
		if (coarse.Count == n)
		{
			var map = new int[n];
			var w1 = new float[n];
			for (int i = 0; i < n; i++) { start[i] = i; map[i] = i; w1[i] = 1f; }
			start[n] = n;
			return new Upsampler(start, map, w1);
		}

		var ring = BuildRing(coarse, maxHops: 3);
		float radius = 1.35f * (float)coarse.NeighborKm;

		for (int i = 0; i < n; i++)
		{
			int parent = coarse.CoarseOfCell[i];
			var dir = grid.Dirs[i];
			float sum = 0f;

			foreach (int c in ring[parent])
			{
				float d = CoarseLayer.GreatCircleKm(dir, coarse.Dirs[c], coarse.RadiusKm);
				if (d >= radius) continue;
				float t = d / radius;
				float w = (1f - t * t) * (1f - t * t);
				sum += w;
			}

			start[i] = index.Count;
			if (sum <= 1e-12f) { index.Add(parent); weight.Add(1f); continue; }

			foreach (int c in ring[parent])
			{
				float d = CoarseLayer.GreatCircleKm(dir, coarse.Dirs[c], coarse.RadiusKm);
				if (d >= radius) continue;
				float t = d / radius;
				float w = (1f - t * t) * (1f - t * t) / sum;
				if (w < 0.02f) continue;
				index.Add(c);
				weight.Add(w);
			}

			float norm = 0f;
			for (int k = start[i]; k < index.Count; k++) norm += weight[k];
			for (int k = start[i]; k < index.Count; k++) weight[k] /= norm;
		}
		start[n] = index.Count;
		return new Upsampler(start, index.ToArray(), weight.ToArray());
	}

	/// <summary>粗层每格的 maxHops 环邻域（含自身），构建期一次。</summary>
	static int[][] BuildRing(CoarseLayer coarse, int maxHops)
	{
		int count = coarse.Count;
		var result = new int[count][];
		var stamp = new int[count];
		var hop = new int[count];
		var queue = new int[count];

		for (int origin = 0; origin < count; origin++)
		{
			int mark = origin + 1;
			int head = 0, tail = 0;
			queue[tail++] = origin;
			stamp[origin] = mark;
			hop[origin] = 0;

			while (head < tail)
			{
				int c = queue[head++];
				if (hop[c] >= maxHops) continue;
				foreach (int nb in coarse.Neighbors[c])
				{
					if (stamp[nb] == mark) continue;
					stamp[nb] = mark;
					hop[nb] = hop[c] + 1;
					queue[tail++] = nb;
				}
			}

			var list = new int[tail];
			Array.Copy(queue, list, tail);
			result[origin] = list;
		}
		return result;
	}

	/// <summary>纬向带均值的降噪（二项 [1,2,1]/4，两遍）：去掉 5° 分桶在纬度上留下的台阶。</summary>
	static float[] SmoothBandMeans(float[] means, int passes)
	{
		int n = means.Length;
		var current = (float[])means.Clone();
		FillNaNBands(current);
		var buffer = new float[n];

		for (int pass = 0; pass < passes; pass++)
		{
			for (int b = 0; b < n; b++)
			{
				float left = b > 0 ? current[b - 1] : current[b];
				float right = b < n - 1 ? current[b + 1] : current[b];
				buffer[b] = (left + 2f * current[b] + right) * 0.25f;
			}
			(current, buffer) = (buffer, current);
		}
		return current;
	}

	/// <summary>空带（合成网格的极区）用最近合法带补齐，避免 NaN 在平滑里扩散。</summary>
	static void FillNaNBands(float[] means)
	{
		int last = -1;
		for (int b = 0; b < means.Length; b++)
		{
			if (!float.IsNaN(means[b])) last = b;
			else if (last >= 0) means[b] = means[last];
		}

		last = -1;
		for (int b = means.Length - 1; b >= 0; b--)
		{
			if (!float.IsNaN(means[b])) last = b;
			else if (last >= 0) means[b] = means[last];
		}
	}

	/// <summary>在带心之间线性插值（带心 = −90 + (b+0.5)·180/N）。</summary>
	static float InterpolateBand(float[] means, float latDeg)
	{
		int buckets = means.Length;
		float x = (latDeg + 90f) / 180f * buckets - 0.5f;
		int b0 = (int)MathF.Floor(x);
		if (b0 < 0) return means[0];
		if (b0 >= buckets - 1) return means[buckets - 1];
		return means[b0] + (means[b0 + 1] - means[b0]) * (x - b0);
	}

	/// <summary>当月全部格子的同纬参考均温：空带补齐、纬向降噪后按格心纬度插值。</summary>
	void BuildLatitudeReference(float[] seaLevelC, Workspace work)
	{
		Array.Clear(work.BandSum);
		for (int i = 0; i < seaLevelC.Length; i++)
		{
			int b = _bucket[i];
			work.BandSum[b] += seaLevelC[i];
		}
		for (int b = 0; b < _bandCount.Length; b++)
			work.BandMean[b] = _bandCount[b] > 0 ? (float)(work.BandSum[b] / _bandCount[b]) : float.NaN;
		var smoothed = SmoothBandMeans(work.BandMean, passes: 2);
		Array.Copy(smoothed, work.BandMean, smoothed.Length);
	}

	/// <summary>纬度闭合 eff(|φ|)：低纬被环流抹平、高纬冷气团浅薄，中纬最清楚（0.5 → 1 → 0.5）。</summary>
	static float LatitudeClosure(float latDeg)
	{
		float x = (MathF.Abs(latDeg) - 45f) / 30f;
		return 0.5f + 0.5f * MathF.Exp(-x * x);
	}

	/// <summary>核半径（跳）：高斯取 2σ，截断误差 e^(−2)≈0.14，尾部由行归一化补回。</summary>
	static int KernelRadiusHops(float sigmaKm, double neighborKm)
	{
		if (neighborKm <= 0) return 1;
		return Math.Max(1, (int)MathF.Ceiling(2f * sigmaKm / (float)neighborKm));
	}

	/// <summary>细层收尾平滑（自身 + 六邻居平均，固定遍数）。</summary>
	void SmoothFine(float[] field, float[] buffer)
	{
		float[] source = field;
		float[] destination = buffer;
		for (int pass = 0; pass < UpsampleSmoothPasses; pass++)
		{
			for (int i = 0; i < _grid.Count; i++)
			{
				float sum = source[i];
				int count = 1;
				foreach (int nb in _grid.Neighbors[i]) { sum += source[nb]; count++; }
				destination[i] = sum / count;
			}
			(source, destination) = (destination, source);
		}

		// 遍数为奇数时结果在 buffer 里，搬回调用方的 field。
		if (!ReferenceEquals(source, field)) Array.Copy(source, field, field.Length);
	}
}
