using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 河网：最终地形上的单流向汇流网络 + 河流掩码。
/// 只依赖 ① 的世界事实（FinalLand 掩码 + 最终高度），不读 ⓪ 的板块划分 / 壳型，也不知道 ① 的噪声场与构造项。
/// 流程：最终地形 → 单流向（严格降高、平局取格索引最小）→ 汇流累积 → 河流掩码；
/// 生产按代表年平均流量判河，历史静态入口使用径流或集水格数判据。
/// 海洋是最终出口：elev ≤ seaLevel 与 FinalLand 严格互补，没有第二套海陆判断。
/// </summary>
public sealed class RiverNetwork
{
	/// <summary>下游格索引（−1 = 出口：入海或内流洼地）。</summary>
	public int[] Downstream { get; private set; } = Array.Empty<int>();
	/// <summary>汇流累积（上游格数 + 1，含自身；海格恒 1）。拓扑量，res 一变含义就变。</summary>
	public int[] FlowAccum { get; private set; } = Array.Empty<int>();
	/// <summary>汇水面积（几何量，km²）= <see cref="FlowAccum"/> × 格面积。
	/// 这是水文里的 <i>catchment area</i>——判断"这条河有多大流域"的唯一正确口径。</summary>
	public double[] FlowAccumKm2 { get; private set; } = Array.Empty<double>();
	/// <summary>河流掩码（FinalLand ∧ 汇流达到阈值）。</summary>
	public bool[] IsRiver { get; private set; } = Array.Empty<bool>();
	/// <summary>内流洼地格数（无更低邻居且不临海的陆格；湖泊语义候选，只计数）。</summary>
	public int SinkCount { get; private set; }
	/// <summary>径流加权汇流（mm；权重 = 逐格年降水；无降水输入时 = 格数）。
	/// 这是"等效水深"不是体积——要体积用 <see cref="RunoffAccumKm3"/>。</summary>
	public float[] RunoffAccum { get; private set; } = Array.Empty<float>();
	/// <summary>径流累积体积（物理量，km³/年）= <see cref="RunoffAccum"/> × 格面积 / 1e6。</summary>
	public double[] RunoffAccumKm3 { get; private set; } = Array.Empty<double>();
	/// <summary>径流河流阈值（mm；= 均雨 × 阈值格数等效）。</summary>
	public float RunoffThreshold { get; private set; }
	/// <summary>本次实际生效的阈值（几何量，km² 汇水面积）——跨 res 可比的唯一口径。</summary>
	public double RiverThresholdKm2 { get; private set; }
	/// <summary>水文路由表面：本类在它上面跑汇流，而不是在 <c>Terrain.HeightM</c> 上。
	/// 开关关闭时与源高度逐点相同 ⇒ 既有行为零漂移。</summary>
	public HydrologyRoutingSurface Routing { get; private set; } = new();

	/// <summary>代表水文年各等长月份的断面平均流量。旧地图没有该列。</summary>
	public float[][] MonthlyDischargeM3s { get; private set; } = Array.Empty<float[]>();
	/// <summary>0 为代表年的平均值，1 起为各月平均值；历史存档缺测时返回 NaN。</summary>
	public double DischargeM3s(int cell, int month = 0)
	{
		if (MonthlyDischargeM3s.Length == 0) return double.NaN;
		if (month != 0) return MonthlyDischargeM3s[month - 1][cell];
		double sum = 0;
		foreach (float[] discharges in MonthlyDischargeM3s) sum += discharges[cell];
		return sum / MonthlyDischargeM3s.Length;
	}

	// 世界概览图从年均 10 m³/s 开始纳入河段，同一河道在各月份共享拓扑。
	internal const double MappedMeanDischargeM3s = 10;
	/// <summary>河流判定阈值（拓扑量：汇流累积格数）。只在固定 res 下有意义：40 格在 res1
	/// （每格 ≈ 607,110 km²）是大陆级流域，在 res4（每格 1,770 km²）= 70,800 km²。
	/// 新代码请用 <c>riverThresholdAreaKm2</c>（km²）。</summary>
	public const int RiverThresholdCells = 40;

	/// <summary>河流判定阈值的物理口径（km²）：70,800 km² = 40 格 × 1,770 km²/格
	/// （res4 下与拓扑口径等价；res1 下 1 格即达标）。</summary>
	public const double RiverThresholdAreaKm2 = 70800.0;

	/// <summary>从已保存的汇流结果装配：逐字段原样赋值，不调用 <see cref="Generate"/>、不重算路由。
	/// 仅校验非空与逐格数组等长；−1 哨兵、阈值原值均保留。</summary>
	internal static RiverNetwork FromSaved(int[] downstream, int[] flowAccum, double[] flowAccumKm2,
		bool[] isRiver, int sinkCount, float[] runoffAccum, double[] runoffAccumKm3,
		float runoffThreshold, double riverThresholdKm2, HydrologyRoutingSurface routing, float[][] monthlyDischargeM3s = null)
	{
		if (routing == null) throw new ArgumentNullException(nameof(routing));
		int n = SavedCount(downstream, nameof(downstream));
		if (routing.RoutingHeightM.Length != n || routing.FillDepthM.Length != n)
			throw new ArgumentException($"路由表面长度 ≠ 格数 {n}", nameof(routing));

		return new RiverNetwork
		{
			Downstream = SavedCopy(downstream, n, nameof(downstream)),
			FlowAccum = SavedCopy(flowAccum, n, nameof(flowAccum)),
			FlowAccumKm2 = SavedCopy(flowAccumKm2, n, nameof(flowAccumKm2)),
			IsRiver = SavedCopy(isRiver, n, nameof(isRiver)),
			SinkCount = sinkCount,
			RunoffAccum = SavedCopy(runoffAccum, n, nameof(runoffAccum)),
			RunoffAccumKm3 = SavedCopy(runoffAccumKm3, n, nameof(runoffAccumKm3)),
			RunoffThreshold = runoffThreshold,
			RiverThresholdKm2 = riverThresholdKm2,
			Routing = routing,
			MonthlyDischargeM3s = monthlyDischargeM3s ?? Array.Empty<float[]>(),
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

	/// <summary>生成河网。<paramref name="riverThresholdCells"/> 是拓扑口径（格数），
	/// <paramref name="riverThresholdAreaKm2"/> 是物理口径（km²），后者优先。
	/// 同 res 下两者完全等价（× 格面积是等价变换）；跨 res 才显出物理阈值尺度无关。</summary>
	public void Generate(Ball ball, TerrainPipeline terrain, float seaLevelM,
		int riverThresholdCells = RiverThresholdCells, float[] annualPrecipMm = null,
		double? riverThresholdAreaKm2 = null, bool? useDepressionFill = null, float[][] monthlyDischargeM3s = null)
		=> Generate(ball, terrain, seaLevelM, riverThresholdCells, annualPrecipMm,
			riverThresholdAreaKm2, useDepressionFill, monthlyDischargeM3s, null);

	internal void Generate(Ball ball, TerrainPipeline terrain, float seaLevelM, HydrologyRoutingPlan routingPlan,
		float[] annualRunoffMm, float[][] monthlyDischargeM3s)
		=> Generate(ball, terrain, seaLevelM, RiverThresholdCells, annualRunoffMm,
			null, null, monthlyDischargeM3s, routingPlan);

	void Generate(Ball ball, TerrainPipeline terrain, float seaLevelM, int riverThresholdCells,
		float[] annualPrecipMm, double? riverThresholdAreaKm2, bool? useDepressionFill,
		float[][] monthlyDischargeM3s, HydrologyRoutingPlan routingPlan)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (terrain == null) throw new ArgumentNullException(nameof(terrain));

		// 水文路由表面
		// 在派生表面上跑汇流而非最终高度：地形事实不动（地貌 / 渲染 / 原始洼地语义不受影响），
		// 填洼只作用于路由；开关关闭 ⇒ RoutingHeightM 与源高度逐点相同 ⇒ 零漂移。
		var hydro = new H3Hydrology();
		// 权重 = 逐格年降水；无降水输入时 WeightedAccum 退化为上游格数（同 FlowAccum），行为不漂移。
		if (routingPlan == null)
		{
			Routing = new HydrologyRoutingSurface();
			Routing.Generate(ball, terrain.HeightM, seaLevelM, useDepressionFill);
			hydro.Generate(ball, Routing.RoutingHeightM, seaLevelM, annualPrecipMm);
		}
		else
		{
			routingPlan.ValidateSource(ball, terrain.HeightM, seaLevelM);
			Routing = routingPlan.Surface;
			hydro.Generate(routingPlan.Flow, annualPrecipMm, routingPlan.UpstreamFirst);
		}
		Downstream = hydro.Downstream;
		FlowAccum = hydro.FlowAccum;
		RunoffAccum = hydro.WeightedAccum;
		SinkCount = hydro.SinkCount;

		// 阈值归一到物理口径
		// 内部判据统一用 km²；同 res 下面积口径与格数口径逐格完全一致（等价变换），跨 res 才显示尺度差异。
		double cellKm2 = SpatialScale.Of(ball).CellAreaKm2;
		double thresholdKm2 = riverThresholdAreaKm2 ?? riverThresholdCells * cellKm2;
		RiverThresholdKm2 = thresholdKm2;

		// 河流判据：有降水 → 径流阈值（均雨 × 阈值格数等效）；无 → 格数判据。
		// 两种情形都换算到"等效格数"再比——RunoffAccum 是 mm（等效水深），格数当量 = 阈值面积 / 格面积。
		float meanPrecip = 1f;
		if (annualPrecipMm != null)
		{
			float sum = 0f;
			for (int i = 0; i < annualPrecipMm.Length; i++) sum += annualPrecipMm[i];
			meanPrecip = sum / annualPrecipMm.Length;
		}
		double thresholdCellsEq = thresholdKm2 / cellKm2;
		RunoffThreshold = meanPrecip * (float)thresholdCellsEq;

		int n = Downstream.Length;
		FlowAccumKm2 = new double[n];
		RunoffAccumKm3 = new double[n];
		for (int i = 0; i < n; i++)
		{
			FlowAccumKm2[i] = FlowAccum[i] * cellKm2;
			RunoffAccumKm3[i] = RunoffAccum[i] * cellKm2 / 1e6;   // mm × km² → km³
		}

		MonthlyDischargeM3s = monthlyDischargeM3s ?? Array.Empty<float[]>();
		IsRiver = new bool[n];
		if (MonthlyDischargeM3s.Length > 0)
		{
			for (int i = 0; i < n; i++) IsRiver[i] = terrain.FinalLand[i] && DischargeM3s(i) >= MappedMeanDischargeM3s;
			return;
		}
		for (int i = 0; i < n; i++)
			IsRiver[i] = terrain.FinalLand[i] && (annualPrecipMm != null
				? RunoffAccum[i] > 0 && RunoffAccum[i] >= RunoffThreshold
				: FlowAccum[i] >= thresholdCellsEq);
	}
}
