using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>从本轮径流和已结算的洼地蓄水重建河网与湖泊展示。</summary>
internal sealed class HydrologySculptingModule(Ball ball)
	: IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "hydrology";
	internal const string HydrologyFact = "hydrology.fields";

	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = Array.AsReadOnly(new[] { SculptingErosionModule.ModuleId });
	public IReadOnlyCollection<string> RequiredFacts { get; } = Array.AsReadOnly(new[]
		{ SculptingErosionModule.TerrainFact, SculptingErosionModule.StorageFact, WaterCycleSculptingModule.WaterFact });
	public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { HydrologyFact });

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, HydrologyPipeline value)
		: WorldSculptingModuleOutput(source, round)
	{
		internal HydrologyPipeline Value { get; } = value ?? throw new ArgumentNullException(nameof(value));
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		var terrain = data.Read<SculptingErosionModule.Result>(SculptingErosionModule.ModuleId);
		var water = data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId);
		var hydrology = new HydrologyPipeline();
		var input = new HydrologyWaterInput(water.Water.RunoffMm, terrain.Water.StandingKm3.ToArray(), water.Water.MonthlyDischargeM3s);
		hydrology.Run(ball, terrain.Terrain, terrain.Surface.SeaLevelM, input, terrain.Routing);
		cancellation.ThrowIfCancellationRequested();
		data.Write(new Result(data.Source, data.Round, hydrology));
	}
}
