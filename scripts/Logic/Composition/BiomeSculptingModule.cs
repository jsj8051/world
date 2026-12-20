using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>每轮按同轮地形、气候与湖泊判别陆格群系的独立模块。</summary>
internal sealed class BiomeSculptingModule(Ball ball)
	: IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "biome.classification";
	internal const string BiomeFact = "biome.land";

	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = Array.AsReadOnly(new[] { HydrologySculptingModule.ModuleId });
	public IReadOnlyCollection<string> RequiredFacts { get; } = Array.AsReadOnly(new[]
	{
		SculptingErosionModule.TerrainFact, WaterCycleSculptingModule.WaterFact, HydrologySculptingModule.HydrologyFact
	});
	public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { BiomeFact });

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, BiomeType?[] value)
		: WorldSculptingModuleOutput(source, round)
	{
		internal BiomeType?[] Value { get; } = value ?? throw new ArgumentNullException(nameof(value));
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		var terrain = data.Read<SculptingErosionModule.Result>(SculptingErosionModule.ModuleId);
		var climate = data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId).Climate;
		var hydrology = data.Read<HydrologySculptingModule.Result>(HydrologySculptingModule.ModuleId).Value;
		var biomes = BiomeClassifier.Classify(ball, terrain.Terrain, climate, hydrology.Lakes, cancellation);
		data.Write(new Result(data.Source, data.Round, biomes));
	}
}
