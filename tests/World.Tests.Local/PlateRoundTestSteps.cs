using System;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Tests;

internal static class PlateRoundTestSteps
{
	// Material/tectonic tests intentionally compose terrain-only rounds, without running a climate year.
	internal sealed class TerrainComposer(Ball ball) : IWorldSculptingRoundComposer<WorldSculptingState, WorldSculptingModuleOutput>
	{
		public WorldSculptingState Compose(SculptingData data, CancellationToken cancellation)
		{
			var transport = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			var topology = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
			var surface = data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId).Surface;
			var elevations = SculptingElevationWriteback.Apply(ball, transport.SourceElevations, transport.Surface, surface,
				topology.Plates, transport.ContactOwners, transport.SampledCells, transport.MissingLocalElevations, cancellation,
				transport.RequiresElevationRebase);
			var states = data.Source.ModuleStates;
			foreach (string id in data.ReadableModuleIds)
				if (data.Read<WorldSculptingModuleOutput>(id) is IWorldSculptingStateUpdate update) states = update.ApplyTo(states);
			return new WorldSculptingState(data.Source.WorldId, data.Source.H3Resolution, data.Source.Radius,
				topology.Plates, surface, elevations, states);
		}
	}

	internal static void ResolveTopology(SculptingData data, Ball ball)
	{
		data.BeginModule(PlateMechanicsModule.ModuleId, new[] { PlateMovementModule.ModuleId, SculptingSurfaceTransportModule.ModuleId });
		new PlateMechanicsModule(ball, new EvolutionSpec()).Execute(data, CancellationToken.None);
		data.CloseModule();
		data.BeginModule(PlateTopologyModule.ModuleId, new[]
			{ PlateMovementModule.ModuleId, SculptingSurfaceTransportModule.ModuleId, PlateMechanicsModule.ModuleId });
		new PlateTopologyModule(ball).Execute(data, CancellationToken.None);
		data.CloseModule();
	}
}
