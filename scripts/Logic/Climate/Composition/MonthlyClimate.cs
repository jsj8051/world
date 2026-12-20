using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 月度气候：12 个月的月温 → 气压 → 诊断风场 → 月降水，外加月极值。
/// <para>三档风按气压强迫、科氏力和各自的摩擦条件求定常环流；月/年均场只保留风带、季风
/// 和准静止热力结构，冷锋/瞬变涡旋属于天气尺度，不在此生成。</para>
/// <para>月温使用全天平均辐照与海陆热惯性，气压带和降水带共享同一套月太阳赤纬。
/// 月降水是绝对量（mm/月），年降水 = Σ12 月——年值由月值涌现，不做"年值分配"。</para>
/// <para>用法：<c>monthly.Compute(grid, spec, baseTempC, ocean.BuildCoastalWarmth(grid), seed)</c>，
/// 读 <c>MonthTempC[6][i]</c>（7 月）/ <c>AnnualPrecipMm[i]</c>（Σ 12 月）。</para>
/// </summary>
public sealed class MonthlyClimate
{
	sealed class MonthWork(PressureFieldModel pressure, int cells)
	{
		public readonly PressureFieldModel.Workspace Pressure = pressure.CreateWorkspace();
		public readonly float[] SeaLevel = new float[cells];
		public readonly float[] ZonalHpa = new float[cells];
		public readonly float[] ResidualHpa = new float[cells];
		public readonly Vector3[] ZonalGradient = new Vector3[cells];
		public readonly Vector3[] ResidualGradient = new Vector3[cells];
	}

	/// <summary>月数（与 <see cref="ClimateSpec.Months"/> 一致；本模型按 12 标定）。</summary>
	public int MonthCount { get; private set; } = 12;

	/// <summary>逐月温度（°C）：<c>[month][cell]</c>。</summary>
	public float[][] MonthTempC { get; private set; } = Array.Empty<float[]>();

	/// <summary>同一次月循环生成的地面、低空和自由风。</summary>
	public WindField Wind { get; private set; }

	/// <summary>逐月降水（mm/月）。</summary>
	public float[][] MonthPrecipMm { get; private set; } = Array.Empty<float[]>();

	/// <summary>年均温（°C）= 12 个月算术均值（涌现，不是独立推导）。</summary>
	public float[] AnnualTempC { get; private set; } = Array.Empty<float>();

	/// <summary>年降水（mm/年）= Σ 12 月。</summary>
	public float[] AnnualPrecipMm { get; private set; } = Array.Empty<float>();

	/// <summary>逐月海平面气压（hPa，绝对量）：<c>[month][cell]</c>。</summary>
	public float[][] MonthPressureHpa { get; private set; } = Array.Empty<float[]>();

	/// <summary>年均气压（hPa）= 12 个月算术均值（涌现，不另算一套）。</summary>
	public float[] AnnualPressureHpa { get; private set; } = Array.Empty<float>();

	/// <summary>最热月均温（°C；柯本 A/E 分界用）。</summary>
	public float[] HotMonthC { get; private set; } = Array.Empty<float>();

	/// <summary>最冷月均温（°C；柯本 A/D 分界用）。</summary>
	public float[] ColdMonthC { get; private set; } = Array.Empty<float>();

	/// <summary>最干月降水（mm）。</summary>
	public float[] DryMonthMm { get; private set; } = Array.Empty<float>();

	/// <summary>最干月所在月份（0–11；柯本干季季节判定用）。</summary>
	public int[] DryMonthIndex { get; private set; } = Array.Empty<int>();

	/// <summary>计算全部月度场。</summary>
	/// <param name="baseTempC">年基温（°C；已含湿润降温修正）。</param>
	/// <param name="coastalWarmth">沿岸洋流冷暖（降水修正用；可为 null）。</param>
	/// <param name="coarse">粗层视图（长波平滑用；null = 恒等层，合成网格口径）。</param>
	public void Compute(ClimateGrid grid, ClimateSpec spec, float[] baseTempC, float[] coastalWarmth, int seed,
		CoarseLayer coarse = null)
		=> Compute(grid, spec, baseTempC, coastalWarmth, seed, coarse, CancellationToken.None);

	internal void Compute(ClimateGrid grid, ClimateSpec spec, float[] baseTempC, float[] coastalWarmth, int seed,
		CoarseLayer coarse, CancellationToken cancellation, DiagnosticWindModel.StaticGeometry staticWindGeometry = null)
	{
		if (grid == null) throw new ArgumentNullException(nameof(grid));
		if (spec == null) throw new ArgumentNullException(nameof(spec));
		if (baseTempC == null || baseTempC.Length != grid.Count)
			throw new ArgumentException("年基温与格数不一致", nameof(baseTempC));

		int n = grid.Count;
		MonthCount = Math.Max(1, spec.Months);
		Allocate(n);

		var insolation = MonthlyInsolation.BuildYear(MonthCount, spec.ObliquityDeg);
		MonthlyTemperatureModel.Compute(grid, spec, baseTempC, insolation, MonthTempC, cancellation);

		var precipitation = new MonthlyPrecipitationModel(grid, spec, coastalWarmth, seed);

		var surfaceWind = new Vector3[MonthCount][];
		var lowWind = new Vector3[MonthCount][];
		var freeWind = new Vector3[MonthCount][];
		var pressure = PressureFieldModel.Create(grid, spec, coarse ?? CoarseLayer.Identity(grid));
		var windGeometry = DiagnosticWindModel.BuildGeometry(grid, spec, staticWindGeometry);
		void RunMonth(int month, MonthWork work)
		{
			cancellation.ThrowIfCancellationRequested();
			float deltaRad = insolation[month].DeclinationRad;
			long timing = WorldBuildProfile.Start();
			PressureTemperatureInput.BuildMonth(grid, spec, MonthTempC[month], work.SeaLevel);
			pressure.BuildMonth(work.SeaLevel, deltaRad, MonthPressureHpa[month], work.Pressure,
				zonalHpa: work.ZonalHpa);
			for (int cell = 0; cell < n; cell++)
				work.ResidualHpa[cell] = MonthPressureHpa[month][cell] - work.ZonalHpa[cell];
			DiagnosticWindModel.BuildGradients(windGeometry, n, work.ZonalHpa, work.ResidualHpa,
				work.ZonalGradient, work.ResidualGradient);
			WorldBuildProfile.Mark(ref timing, "monthly-detail pressure");
			var winds = DiagnosticWindModel.Compute(windGeometry, grid, spec,
				work.ZonalGradient, work.ResidualGradient, cancellation);
			WorldBuildProfile.Mark(ref timing, "monthly-detail wind total");
			surfaceWind[month] = winds.Surface;
			lowWind[month] = winds.Low;
			freeWind[month] = winds.Free;
			precipitation.BuildMonth(deltaRad, lowWind[month], MonthPrecipMm[month]);
			WorldBuildProfile.Mark(ref timing, "monthly-detail precipitation");
		}

		// 生产网格的 12 个月彼此独立；小网格与测试走串行，避免并行开销和非确定性诊断。
		if (n >= 20_000 && MonthCount > 1)
		{
			var options = new ParallelOptions
			{
				CancellationToken = cancellation,
				MaxDegreeOfParallelism = Math.Min(16, System.Environment.ProcessorCount),
			};
			try
			{
				Parallel.For(0, MonthCount, options, () => new MonthWork(pressure, n),
					(month, _, work) => { RunMonth(month, work); return work; }, _ => { });
			}
			catch (AggregateException error)
			{
				foreach (var inner in error.InnerExceptions)
					if (inner is OperationCanceledException) throw new OperationCanceledException("月度气候计算被取消", inner);
				throw;
			}
		}
		else
		{
			var work = new MonthWork(pressure, n);
			for (int m = 0; m < MonthCount; m++) RunMonth(m, work);
		}

		Wind = WindAnnualSummary.Create(surfaceWind, lowWind, freeWind);
		TemperatureAnnualSummary.Compute(MonthTempC, AnnualTempC, HotMonthC, ColdMonthC);
		PrecipitationAnnualSummary.Compute(MonthPrecipMm, AnnualPrecipMm, DryMonthMm, DryMonthIndex);
		PressureAnnualSummary.Compute(MonthPressureHpa, AnnualPressureHpa);
	}

	void Allocate(int n)
	{
		MonthTempC = new float[MonthCount][];
		MonthPrecipMm = new float[MonthCount][];
		MonthPressureHpa = new float[MonthCount][];
		for (int m = 0; m < MonthCount; m++)
		{
			MonthTempC[m] = new float[n];
			MonthPrecipMm[m] = new float[n];
			MonthPressureHpa[m] = new float[n];
		}

		AnnualTempC = new float[n];
		AnnualPrecipMm = new float[n];
		AnnualPressureHpa = new float[n];
		HotMonthC = new float[n];
		ColdMonthC = new float[n];
		DryMonthMm = new float[n];
		DryMonthIndex = new int[n];
	}

}
