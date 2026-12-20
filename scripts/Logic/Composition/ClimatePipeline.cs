using System;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 气候强迫阶段生成温度、气压、风、洋流与降雨倾向，
/// 只消费 ① 的世界事实（海陆 / 海岸距离 / 海拔），不看生成依据。
/// <para>没有时间积分：12 个月是同一雕刻轮的季节剖面；两次洋流求解都是同一轮内的数值求解遍数，不是时间步。</para>
/// <para>次序不可换（后段吃前段产物）：洋流基准解是本轮唯一冷暖源，温度、月降水、存档洋流展示与
/// 生物群系共用同一份 <c>coastalWarmth</c>。</para>
/// </summary>
public sealed class ClimatePipeline
{
	/// <summary>降水场（年 = Σ 月）。强迫阶段为倾向值，世界发布阶段采用水循环的实际降水快照。</summary>
	public PrecipitationModel Precipitation { get; private set; } = new();

	/// <summary>温度事实（年均 + 逐月 + 月极值）。</summary>
	public Temperature Temperature { get; private set; } = new();

	/// <summary>风事实（三套视图：地面 / 低空 / 自由，各含逐月 + 年合成）。</summary>
	public WindField Wind { get; private set; }

	/// <summary>气压事实（逐月 + 年均，hPa）。</summary>
	public PressureField Pressure { get; private set; } = new();

	/// <summary>洋流事实（方向 / 冷暖 / 强度 / 流函数）。</summary>
	public OceanCurrentModel OceanCurrents { get; private set; } = new();

	/// <summary>最干月降水（mm）。</summary>
	public float[] DryMonthMm { get; private set; } = Array.Empty<float>();

	/// <summary>最干月月份（0–11）。</summary>
	public int[] DryMonthIndex { get; private set; } = Array.Empty<int>();

	/// <summary>本轮唯一冷暖源：温度、月降水、存档洋流展示与生物群系都消费它。</summary>
	internal float[] CoastalWarmth { get; private set; } = Array.Empty<float>();

	/// <summary>导入地图：直接装配已保存的气候结果（不重算温度、降水、风或洋流）。</summary>
	internal void LoadSaved(PrecipitationModel precipitation, Temperature temperature, PressureField pressure,
		OceanCurrentModel oceanCurrents, WindField wind, float[] dryMonthMm,
		int[] dryMonthIndex)
	{
		Precipitation = precipitation ?? throw new ArgumentNullException(nameof(precipitation));
		Temperature = temperature ?? throw new ArgumentNullException(nameof(temperature));
		Pressure = pressure ?? throw new ArgumentNullException(nameof(pressure));
		OceanCurrents = oceanCurrents ?? throw new ArgumentNullException(nameof(oceanCurrents));
		Wind = wind ?? throw new ArgumentNullException(nameof(wind));
		DryMonthMm = dryMonthMm ?? throw new ArgumentNullException(nameof(dryMonthMm));
		DryMonthIndex = dryMonthIndex ?? throw new ArgumentNullException(nameof(dryMonthIndex));
	}

	internal ClimatePipeline WithPrecipitation(float[][] monthlyMm)
	{
		var rain = PrecipitationModel.FromMonthly(monthlyMm, out float[] dryMm, out int[] dryIndex);
		return new ClimatePipeline
		{
			Precipitation = rain, Temperature = Temperature, Wind = Wind, Pressure = Pressure,
			OceanCurrents = OceanCurrents, CoastalWarmth = CoastalWarmth,
			DryMonthMm = dryMm, DryMonthIndex = dryIndex,
		};
	}

	/// <param name="seed">世界种子（用于降水噪声，阶段不收 <see cref="WorldSpec"/>）。</param>
	public void Run(Ball ball, TerrainPipeline terrain, float seaLevelM, ClimateSpec spec, int seed)
		=> Run(ball, terrain, seaLevelM, spec, seed, CancellationToken.None);

	/// <param name="coarseLayer">调用方持有的粗层视图；null = 本轮用细层恒等视图。不缓存跨轮状态。</param>
	internal void Run(Ball ball, TerrainPipeline terrain, float seaLevelM, ClimateSpec spec, int seed,
		CancellationToken cancellation, CoarseLayer coarseLayer = null, DiagnosticWindModel.StaticGeometry staticWindGeometry = null)
		=> Compute(ball, terrain, seaLevelM, spec, seed, cancellation, coarseLayer, staticWindGeometry, includeOceanProjection: true);

	/// <summary>仅计算参与本轮反馈的气候强迫；未发布的中间轮无需生成存档洋流。</summary>
	internal void RunForcing(Ball ball, TerrainPipeline terrain, float seaLevelM, ClimateSpec spec, int seed,
		CancellationToken cancellation, CoarseLayer coarseLayer, DiagnosticWindModel.StaticGeometry staticWindGeometry)
		=> Compute(ball, terrain, seaLevelM, spec, seed, cancellation, coarseLayer, staticWindGeometry, includeOceanProjection: false);

	void Compute(Ball ball, TerrainPipeline terrain, float seaLevelM, ClimateSpec spec, int seed,
		CancellationToken cancellation, CoarseLayer coarseLayer, DiagnosticWindModel.StaticGeometry staticWindGeometry,
		bool includeOceanProjection)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (terrain == null) throw new ArgumentNullException(nameof(terrain));
		if (spec == null) throw new ArgumentNullException(nameof(spec));

		long timing = WorldBuildProfile.Start();
		var grid = ClimateGrid.From(ball, terrain, seaLevelM);

		var prevailing = PrevailingWind.BuildAll(grid.Dirs, spec.RotationSpeed, spec.Prograde);
		var relaxationCells = OceanCurrentModel.BuildRelaxationCells(grid);
		WorldBuildProfile.Mark(ref timing, "climate-input");
		OceanCurrents.Compute(grid, spec, prevailing, oceanTempC: null, initialPsi: null, iterationCap: 40,
			relaxationCells, cancellation);
		WorldBuildProfile.Mark(ref timing, "ocean-baseline");
		cancellation.ThrowIfCancellationRequested();
		var coastalWarmth = OceanCurrents.BuildCoastalWarmth(grid);
		CoastalWarmth = coastalWarmth;

		var baseTemperature = new TemperatureModel();
		baseTemperature.Compute(grid, spec, coastalWarmth);

		var precipEstimate = PrecipitationModel.EstimateAnnualMm(grid, coastalWarmth);
		TemperatureModel.ApplyWetCooling(baseTemperature.AnnualC, precipEstimate, spec);

		var monthly = new MonthlyClimate();
		// 长波平滑只在 res2 粗层做（res4 上 650 km 核要 27 跳，放不下）；小世界直接用细层。
		var coarse = coarseLayer ?? CoarseLayer.Identity(grid);
		WorldBuildProfile.Mark(ref timing, "monthly-input");
		monthly.Compute(grid, spec, baseTemperature.AnnualC, coastalWarmth, seed, coarse, cancellation, staticWindGeometry);
		WorldBuildProfile.Mark(ref timing, "monthly-climate");
		cancellation.ThrowIfCancellationRequested();

		Temperature.Adopt(monthly);
		Precipitation.Adopt(monthly);
		Wind = monthly.Wind;
		Pressure.Adopt(monthly);
		DryMonthMm = monthly.DryMonthMm;
		DryMonthIndex = monthly.DryMonthIndex;
		if (!includeOceanProjection) return;

		// 存档场：自由低层风年合成 + 年均温热成风，只定方向 / 强度 / ψ；冷暖沿用基准解。
		// 热启动基准解的 ψ；40 + 100 遍足够，不是时间步。
		OceanCurrents.Compute(grid, spec, monthly.Wind.Free.Annual, monthly.AnnualTempC,
			initialPsi: OceanCurrents.Psi, iterationCap: 100, relaxationCells, cancellation);
		OceanCurrents.AdoptWarmth(coastalWarmth);
		WorldBuildProfile.Mark(ref timing, "ocean-archive");
	}
}
