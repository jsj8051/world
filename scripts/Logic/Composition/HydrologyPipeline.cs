using World.H3Grid;               // Ball
using World.Utils;
using World.Data;

namespace World.Logic;

/// <summary>
/// ③ 水文阶段：河网与流域 → 原始洼地与湖泊 → 河图、河线和水体连接。
/// <para>四个水系统概念不互相吞并：河网拓扑 / 流域归属 / 湖泊状态 / 水体连接。
/// <c>Basins</c>（路由表面上的流域）与 <c>DepressionBasins</c>（原始地形洼地）并列且不同——
/// 填洼只改变"水怎么走"，不改变"湖是否存在"。</para>
/// </summary>
public sealed class HydrologyPipeline
{
	public RiverNetwork Rivers { get; private set; }
	/// <summary>河网图（水文事实）。</summary>
	public RiverGraph RiverTopology { get; private set; }
	/// <summary>连续河线，只表达图、不改图。</summary>
	public RiverGeometry RiverLines { get; private set; }
	/// <summary>路由表面上的流域拓扑；不判湖（湖只看 <see cref="DepressionBasins"/>）。</summary>
	public BasinGraph Basins { get; private set; }
	/// <summary>原始高度上的汇流（不填洼）；生成中间量，不入存档。</summary>
	public H3Hydrology RawHydro { get; private set; }
	/// <summary>原始地形的内流洼地分区：湖泊是否存在的判据来源。
	/// 若按路由流域派生，开启填洼后内流湖会全部消失（实测 3,671 → 0）。</summary>
	public BasinGraph DepressionBasins { get; private set; }
	/// <summary>湖泊状态层，按水量平衡判存亡。</summary>
	public LakeState Lakes { get; private set; }
	/// <summary>水系拓扑：只连接既有水体。</summary>
	public WaterTopology WaterSystem { get; private set; }

	/// <summary>导入地图：直接装配已保存的水文结果（不重跑汇流、填洼、判湖或连水系）。</summary>
	internal static HydrologyPipeline FromSaved(RiverNetwork rivers, RiverGraph riverTopology,
		RiverGeometry riverLines, BasinGraph basins, LakeState lakes, WaterTopology waterSystem)
	{
		return new HydrologyPipeline
		{
			Rivers = rivers ?? throw new System.ArgumentNullException(nameof(rivers)),
			RiverTopology = riverTopology ?? throw new System.ArgumentNullException(nameof(riverTopology)),
			RiverLines = riverLines ?? throw new System.ArgumentNullException(nameof(riverLines)),
			Basins = basins ?? throw new System.ArgumentNullException(nameof(basins)),
			Lakes = lakes ?? throw new System.ArgumentNullException(nameof(lakes)),
			WaterSystem = waterSystem ?? throw new System.ArgumentNullException(nameof(waterSystem)),
			// RawHydro / DepressionBasins are generation intermediates, not part of the saved map.
			RawHydro = null,
			DepressionBasins = null,
		};
	}

	/// <summary>只建立排水拓扑。首轮水循环之前没有累计径流和内陆蓄水。</summary>
	internal void Initialize(Ball ball, TerrainPipeline terrain, float seaLevelM)
	{
		int count = terrain.HeightM.Length;
		Run(ball, terrain, seaLevelM, new float[count], new double[count]);
	}

	public void Run(Ball ball, TerrainPipeline terrain, float seaLevelM,
		PrecipitationModel precipitation)
		=> Run(ball, terrain, seaLevelM, precipitation.AnnualMm, null);

	internal void Run(Ball ball, TerrainPipeline terrain, float seaLevelM,
		HydrologyWaterInput water, HydrologyRoutingPlan routingPlan)
		=> Run(ball, terrain, seaLevelM, water.RunoffMm, water.StandingWaterKm3, water.MonthlyDischargeM3s, routingPlan);

	void Run(Ball ball, TerrainPipeline terrain, float seaLevelM, float[] runoff, double[] standingWaterKm3,
		float[][] monthlyDischarge = null, HydrologyRoutingPlan routingPlan = null)
	{
		long timing = WorldBuildProfile.Start();
		Rivers = new RiverNetwork();
		Rivers.Generate(ball, terrain, seaLevelM, routingPlan, runoff, monthlyDischarge);
		WorldBuildProfile.Mark(ref timing, "hydrology routing and accumulation");
		Basins = new BasinGraph();
		Basins.Generate(ball, terrain, Rivers);
		WorldBuildProfile.Mark(ref timing, "hydrology routed basins");

		RawHydro = new H3Hydrology();
		RawHydro.Generate(ball, terrain.HeightM, seaLevelM, runoff);
		WorldBuildProfile.Mark(ref timing, "hydrology raw accumulation");
		DepressionBasins = new BasinGraph();
		DepressionBasins.Generate(ball, terrain, RawHydro.Downstream, RawHydro.WeightedAccum);

		Lakes = new LakeState();
		if (standingWaterKm3 == null) Lakes.Generate(ball, terrain.HeightM, DepressionBasins, runoff);
		else Lakes.GenerateFromStorage(ball, terrain.HeightM, DepressionBasins, standingWaterKm3);
		int[] lakeAtCell = null;
		if (monthlyDischarge != null)
			lakeAtCell = Lakes.ConnectStoredWater(ball, terrain.HeightM, DepressionBasins, Rivers, monthlyDischarge[^1]);
		RiverTopology = new RiverGraph();
		RiverTopology.Generate(ball, terrain, Rivers, lakeAtCell);
		RiverLines = new RiverGeometry();
		RiverLines.Generate(ball, RiverTopology, Rivers);
		WaterSystem = new WaterTopology();
		WaterSystem.Generate(ball, terrain, Rivers, RiverTopology, Basins, Lakes, lakeAtCell);
	}
}
