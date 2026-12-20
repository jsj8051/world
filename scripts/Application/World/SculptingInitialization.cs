using System.Threading;
using World.Data;
using World.Logic;

namespace World.Application.World;

/// <summary>为雕刻会话准备第零轮和后续推进状态。普通地图生成不需要这份状态。</summary>
internal sealed record SculptingInitialization(WorldGenSimulation Simulation, WorldGenSimulation.State State,
	WorldSculptingGeneration Sculpting, WorldSpec Spec)
{
	internal static SculptingInitialization Prepare(WorldGenSimulation simulation, WorldSpec spec, CancellationToken token)
	{
		var state = simulation.PrepareInitialWorld(spec, token);
		var sculpting = new WorldSculptingGeneration(simulation.Ball, state.Plate, state.Terrain, spec);
		token.ThrowIfCancellationRequested();
		return new SculptingInitialization(simulation, state, sculpting, spec);
	}
}
