using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

internal delegate HydrologyRoutingPlan SelectDrainage(Ball grid, float[] heights, float seaLevelM);
internal delegate RiverNetwork AccumulateRunoff(Ball grid, ClassifiedTerrain terrain, ClimateFacts climate,
	HydrologyRoutingPlan routing, CancellationToken cancellation);

/// <summary>水文在任务开始前解析选路与径流。每个阶段只收到自己使用的入口。</summary>
internal static class HydrologyAlgorithms
{
	internal static readonly AlgorithmChoice LowestNeighbor = new("lowest-neighbor");
	internal static readonly AlgorithmChoice ValleyConfluence = new("valley-confluence");
	internal static readonly AlgorithmChoice RegionalRunoffRule = new("regional");

	internal static readonly AlgorithmChoice AnnualRunoffRule = new("annual");

	internal static SelectDrainage BindRouting(AlgorithmChoice choice)
	{
		const string step = "水文/选路";
		choice.RequireVersionOne(step);
		if (choice == LowestNeighbor) return static (grid, height, sea) => new HydrologyRoutingPlan(grid, height, sea);
		if (choice == ValleyConfluence) return HydrologyRoutingPlan.ForRiverValleys;
		throw choice.Unknown(step);
	}

	internal static AccumulateRunoff BindRunoff(AlgorithmChoice choice)
	{
		const string step = "水文/径流";
		choice.RequireVersionOne(step);
		if (choice == RegionalRunoffRule) return RegionalRunoff.Route;
		if (choice == AnnualRunoffRule) return RegionalRunoff.Annual;
		throw choice.Unknown(step);
	}
}
