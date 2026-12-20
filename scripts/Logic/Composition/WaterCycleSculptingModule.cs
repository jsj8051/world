using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>在构造地形上结算本轮水流与湖盆蓄水，供随后侵蚀读取本轮径流。</summary>
internal sealed class WaterCycleSculptingModule : IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "water.cycle";
	internal const string WaterFact = "water.settled";
	readonly PlanetWaterCycle _cycle;
	readonly Ball _ball;

	internal WaterCycleSculptingModule(Ball ball, CoarseLayer coarse = null)
	{
		_ball = ball;
		_cycle = new PlanetWaterCycle(ball, coarse);
	}

	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = new[] { ClimateSculptingModule.ModuleId };
	public IReadOnlyCollection<string> RequiredFacts { get; } = new[]
		{ SculptingTerrainModule.TerrainFact, ClimateSculptingModule.ForcingFact };
	public IReadOnlyCollection<string> ProducedFacts { get; } = new[] { WaterFact };

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round,
		WaterCycleResult water, ClimatePipeline climate, HydrologyRoutingPlan routing)
		: WorldSculptingModuleOutput(source, round)
	{
		internal WaterCycleResult Water { get; } = water;
		internal ClimatePipeline Climate { get; } = climate;
		internal HydrologyRoutingPlan Routing { get; } = routing;
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		var terrain = data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId);
		var forcing = data.Read<ClimateSculptingModule.Result>(ClimateSculptingModule.ModuleId).Value;
		long timing = WorldBuildProfile.Start();
		var routing = new HydrologyRoutingPlan(_ball, terrain.Terrain.HeightM, terrain.Surface.SeaLevelM);
		var water = _cycle.Settle(data.Source.ModuleStates.Find<PlanetWaterState>(), terrain.Terrain.HeightM,
			terrain.Surface.SeaLevelM, forcing.Temperature.MonthlyC, forcing.Wind.Low,
			forcing.Precipitation.MonthlyMm, cancellation, routing);
		var climate = forcing.WithPrecipitation(water.PrecipitationMm);
		WorldBuildProfile.Mark(ref timing, "planet water settlement");
		data.Write(new Result(data.Source, data.Round, water, climate, routing));
	}
}
