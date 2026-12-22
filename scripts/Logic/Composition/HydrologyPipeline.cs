using System.Threading;
using World.H3Grid;

namespace World.Logic;

/// <summary>沿最终河床汇流，划分流域并生成河网。</summary>
internal static class HydrologyPipeline
{
	internal static HydrologyFacts Generate(Ball ball, ClassifiedTerrain terrain, float seaLevelM,
		ClimateFacts climate, HydrologyRoutingPlan routingPlan, AccumulateRunoff accumulate, CancellationToken cancellation)
	{
		long timing = WorldBuildProfile.Start();
		var geometry = terrain.Geometry;
		if (geometry.Grid != ball || geometry.SeaLevelM != seaLevelM)
			throw new System.ArgumentException("地形与水文网格或海平面不一致");
		var rivers = accumulate(ball, terrain, climate, routingPlan, cancellation);
		WorldBuildProfile.Mark(ref timing, "hydrology routing and accumulation");
		var basins = BasinGraph.Build(ball, geometry.FinalLand.AsSpan(), rivers.Downstream.AsSpan());
		WorldBuildProfile.Mark(ref timing, "hydrology routed basins");

		cancellation.ThrowIfCancellationRequested();
		rivers = RiverSources.Mark(ball, terrain, rivers, routingPlan);
		WorldBuildProfile.Mark(ref timing, "hydrology river sources");

		var topology = RiverGraph.Build(ball, rivers, routingPlan.LandUpstreamFirst);
		var lines = RiverGeometry.Build(ball, topology, rivers);
		var waterSystem = WaterTopology.Build(rivers, topology, basins, routingPlan.LandUpstreamFirst);
		return new HydrologyFacts(rivers, topology, lines, basins, LakeState.WithoutLakes(basins), waterSystem);
	}
}
