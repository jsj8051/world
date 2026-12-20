using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.Data.Work;
using World.H3Grid;

namespace World.Logic;

/// <summary>从静态陆面和一个代表水文年生成可保存的地图，不建立地壳演化会话。</summary>
public static class StaticWorldGenerator
{
	sealed record StaticWorld(WorldFacts Facts) : IWorldFactsSource;

	public static IWorldFactsSource Generate(Ball ball, WorldSpec spec, CancellationToken cancellation = default,
		StaticTerrainStyle style = StaticTerrainStyle.FixedCoast, StaticClimateStyle climateStyle = StaticClimateStyle.Standard,
		Action<WorkSignal> report = null)
	{
		if (!Enum.IsDefined(climateStyle)) throw new ArgumentOutOfRangeException(nameof(climateStyle));
		var (plate, surface, tectonic) = StaticTerrainGenerator.ComposeSurface(ball, spec, cancellation, style, report);
		float sea = spec.Terrain.SeaLevelM;
		var drained = BasinDrainage.Shape(ball, surface, sea);
		cancellation.ThrowIfCancellationRequested();
		var height = ValleyCarver.Carve(ball, drained, sea, spec.Terrain.PlainsIncisionM);
		var terrain = new TerrainPipeline();
		terrain.SetSurface(ball, height, sea, tectonic);
		cancellation.ThrowIfCancellationRequested();

		report?.Invoke(WorkSignal.Started("climate", "计算气温、风场与降水"));
		var coarse = ball.Res > 2 ? CoarseLayer.Parent(ball, 2) : null;
		var forcing = new ClimatePipeline();
		bool regional = climateStyle == StaticClimateStyle.TerrainDriven;
		var parameters = regional ? RegionalClimate(spec.Climate) : spec.Climate;
		forcing.Run(ball, terrain, sea, parameters, spec.Seed, cancellation, coarse);
		cancellation.ThrowIfCancellationRequested();
		float[][] condensation = null;
		if (regional)
		{
			coarse ??= CoarseLayer.Identity(ClimateGrid.From(ball, terrain, sea));
			condensation = new OrographicCondensation(ball, height, sea, parameters.OrographicGain)
				.Build(forcing.Wind.Low, forcing.Precipitation.MonthlyMm, cancellation);
		}

		cancellation.ThrowIfCancellationRequested();
		report?.Invoke(WorkSignal.Started("hydrology", "生成河网、湖泊与流域"));
		// 只在河谷定形后建最终路由。实际降水、地表径流、月流量与年末蓄水来自同一次结算。
		var routing = new HydrologyRoutingPlan(ball, height, sea, useFill: false);
		var water = new PlanetWaterCycle(ball, coarse).Settle(null, height, sea, forcing.Temperature.MonthlyC,
			forcing.Wind.Low, forcing.Precipitation.MonthlyMm, cancellation, routing, condensation);
		var climate = forcing.WithPrecipitation(water.PrecipitationMm);
		var hydrology = new HydrologyPipeline();
		var input = new HydrologyWaterInput(water.RunoffMm, water.State.StandingKm3.ToArray(), water.MonthlyDischargeM3s);
		hydrology.Run(ball, terrain, sea, input, routing);
		cancellation.ThrowIfCancellationRequested();

		report?.Invoke(WorkSignal.Started("index", "划分生物群系并建立地图索引"));
		var index = new IndexPipeline();
		index.Run(ball, terrain, hydrology.Rivers);
		var biomes = BiomeClassifier.Classify(ball, terrain, climate, hydrology.Lakes, cancellation);
		var facts = new WorldFacts(ball, plate, terrain, climate, hydrology, index, null, sea, biomeByCell: biomes);
		cancellation.ThrowIfCancellationRequested();
		return new StaticWorld(facts);
	}

	static ClimateSpec RegionalClimate(ClimateSpec source)
	{
		// 保留调用方设置的相对强弱。减少纬向热扩散和降水估值的预冷，保留海拔递减与沿岸热交换。
		var climate = new ClimateSpec();
		source.CopyTo(climate);
		climate.MeridionalHeatDiffusivity *= 0.32f;
		climate.WetCoolingCPerMm *= 0.3f;
		return climate;
	}
}
