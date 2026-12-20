using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>以本轮已结算径流侵蚀地表，保守处理湖盆改变排出的存水，输出最终地形。</summary>
internal sealed class SculptingErosionModule(Ball ball, TerrainSpec spec, long stepYears, PlateLoadFlexure flexure)
	: IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "surface.erosion";
	internal const string TerrainFact = "terrain.eroded";
	internal const string StorageFact = "water.retained";
	readonly SculptingErosion _erosion = new(ball, spec, stepYears);
	readonly SurfaceWaterStorage _storage = new(ball);

	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = new[] { WaterCycleSculptingModule.ModuleId };
	public IReadOnlyCollection<string> RequiredFacts { get; } = new[]
		{ SculptingTerrainModule.TerrainFact, WaterCycleSculptingModule.WaterFact };
	public IReadOnlyCollection<string> ProducedFacts { get; } = new[] { TerrainFact, StorageFact };

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round,
		SculptingSurfaceState surface, PlatePipeline plate, TerrainPipeline terrain,
		PlanetWaterState water, HydrologyRoutingPlan routing)
		: WorldSculptingModuleOutput(source, round), IWorldSculptingStateUpdate
	{
		internal SculptingSurfaceState Surface { get; } = surface;
		internal PlatePipeline Plate { get; } = plate;
		internal TerrainPipeline Terrain { get; } = terrain;
		internal PlanetWaterState Water { get; } = water;
		internal HydrologyRoutingPlan Routing { get; } = routing;
		public SculptingModuleStates ApplyTo(SculptingModuleStates states) => states.With(Water);
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		var source = data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId);
		var water = data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId);
		long timing = WorldBuildProfile.Start();
		var columns = source.Surface.ContinentalCrust.ToArray();
		var routingHeights = (float[])source.Terrain.HeightM.Clone();
		_erosion.Apply(routingHeights, columns, source.Surface.SeaLevelM, water.Water.RunoffMm, cancellation);
		var surface = flexure.ApplySurfaceExchange(source.Surface, columns, cancellation);
		var heights = surface.HeightM.ToArray();
		if (heights.AsSpan().SequenceEqual(source.Terrain.HeightM))
		{
			data.Write(new Result(data.Source, data.Round, surface, source.Plate, source.Terrain,
				water.Water.State, water.Routing));
			WorldBuildProfile.Mark(ref timing, "sculpting erosion");
			return;
		}

		var terrain = new TerrainPipeline();
		terrain.SetSurface(ball, heights, source.Surface.SeaLevelM, source.Terrain.Tectonic);
		var plate = new PlatePipeline();
		plate.SetSurface(new WorldSurfaceInput(source.Plate.PlateOfCell, source.Plate.Plates,
			source.Plate.Crust, heights, source.Plate.Boundaries, source.Plate.Boundary));
		var routing = new HydrologyRoutingPlan(ball, heights, source.Surface.SeaLevelM);
		var retained = _storage.Redistribute(water.Water.State, source.Terrain.HeightM, water.Routing,
			heights, source.Surface.SeaLevelM, routing, cancellation);
		data.Write(new Result(data.Source, data.Round, surface, plate, terrain, retained, routing));
		WorldBuildProfile.Mark(ref timing, "sculpting erosion");
	}
}
