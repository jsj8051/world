using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

static class HydrologyRoutingTests
{
	internal static void BasinPartitionPreservesFirstCellOrder()
	{
		// 两条支流在 4 汇合后经 6 入海，1 和 3 汇入内流洼底 2。格序与出口序相反。
		bool[] land = { true, true, true, true, true, true, true, false };
		int[] downstream = { 4, 2, -1, 1, 6, 4, 7, -1 };
		var partition = BasinPartition.Build(land, downstream);
		Program.True(partition.BasinId.SequenceEqual(new[] { 0, 1, 1, 1, 0, 0, 0, -1 })
			&& partition.Outlet.SequenceEqual(new[] { 6, 2 })
			&& partition.Kind.SequenceEqual(new[] { (int)BasinGraph.BasinKind.Ocean, (int)BasinGraph.BasinKind.Endorheic }),
			"分区按首个成员编号，合流支路共享出口，海格不入流域");
		Program.Throws(() => BasinPartition.Build(new[] { true, true }, new[] { 1, 0 }), "下游成环时应拒绝分区");
	}

	internal static void RawDepressionsAndRoutedBasinsMatchDownstreamChains()
	{
		var ball = new Ball(1, 2);
		var random = new Random(957);
		var heights = ball.CellIds.Select(_ => (float)random.Next(-2, 18)).ToArray();
		var land = heights.Select(h => h > 0).ToArray();
		var area = ball.ExactCellAreasKm2.ToArray();
		var raw = new HydrologyFlowTopology(ball, heights, 0);
		var routed = new HydrologyFlowTopology(ball, BasinSpillSurface.Build(ball, heights, 0), 0);
		Program.True(!raw.Downstream.SequenceEqual(routed.Downstream), "样本应包含填洼改道");
		foreach (var next in new[] { raw.Downstream, routed.Downstream })
		{
			// 逐格独立追踪，不共享路径或使用生产分区算法。
			int Terminal(int cell)
			{
				if (!land[cell]) return -1;
				while (next[cell] >= 0 && land[next[cell]]) cell = next[cell];
				return cell;
			}
			var terminal = Enumerable.Range(0, land.Length).Select(Terminal).ToArray();
			var outlets = terminal.Where(i => i >= 0).Distinct().ToArray();
			var partition = BasinPartition.Build(land, next.AsSpan());
			var graph = BasinGraph.Build(ball, land, next.AsSpan());
			Program.True(partition.Outlet.SequenceEqual(outlets)
				&& partition.BasinId.SequenceEqual(terminal.Select(i => Array.IndexOf(outlets, i)))
				&& graph.TerminalCell.SequenceEqual(terminal)
				&& graph.TerminatesAtOcean.SequenceEqual(terminal.Select(i => i >= 0 && next[i] >= 0))
				&& graph.Area.SequenceEqual(outlets.Select(i => terminal.Count(t => t == i)))
				&& graph.AreaKm2.SequenceEqual(outlets.Select(i => Enumerable.Range(0, land.Length).Where(c => terminal[c] == i).Sum(c => area[c]))),
				"原始地形与路由地形必须各自遵守下游链，完整流域表保留实际面积");
		}
	}

	internal static void SharedRoutingPreservesWeightedFlowAndRejectsAnotherSurface()
	{
		var ball = new Ball(1, 2);
		int count = ball.CellIds.Length;
		var random = new Random(957);
		var heights = Enumerable.Range(0, count).Select(_ => (float)random.Next(-2, 12)).ToArray();
		var original = (float[])heights.Clone();
		var plan = new HydrologyRoutingPlan(ball, heights, 0);
		var directions = plan.Flow.Downstream.ToArray();
		var regions = Enumerable.Repeat(new TerrainRegion(Landform.Plain, ElevationLevel.Lowland), count).ToArray();
		var terrain = new ClassifiedTerrain(TerrainFacts.FromOwnedHeight(ball, heights, 0), regions);
		var climate = new ClimateFacts(terrain, Enumerable.Repeat(new CellClimate(TemperatureLevel.Warm,
			RainfallLevel.Abundant, ThermalSeason.Stable, RainSeason.Even), count).ToArray());
		var first = RegionalRunoff.Route(ball, terrain, climate, plan, default);
		var second = RegionalRunoff.Route(ball, terrain, climate, plan, default);
		Program.Throws(() => RegionalRunoff.Route(ball, terrain, null, plan, default), "缺少气候时拒绝汇流");
		var other = new ClimateFacts(new ClassifiedTerrain(TerrainFacts.FromHeight(new Ball(1, 2), heights, 0),
			regions.ToArray()), new CellClimate[count]);
		Program.Throws(() => RegionalRunoff.Route(ball, terrain, other, plan, default), "拒绝格数相同但来自另一网格的气候");
		Program.True(first.FlowAccum.SequenceEqual(second.FlowAccum) && first.RunoffAccumKm3.SequenceEqual(second.RunoffAccumKm3),
			"相同地形和降水等级应产生一致的汇水面积与径流");
		Program.True(heights.SequenceEqual(original) && plan.Flow.Downstream.SequenceEqual(directions),
			"选路与多次汇流不能修改原始地形或共享流向");
		Program.Throws(() => plan.ValidateSource(ball, (float[])heights.Clone(), 0), "拒绝另一份地形的路由计划");
		Program.Throws(() => plan.ValidateSource(ball, heights, 1), "拒绝另一海平面的路由计划");
		Program.Throws(() => plan.ValidateSource(new Ball(1, 2), heights, 0), "拒绝另一网格的路由计划");
	}

	internal static void CarvingKeepsInlandRoutesAndRechecksTheCoast()
	{
		var ball = new Ball(1, 2);
		var before = Enumerable.Repeat(20f, ball.CellIds.Length).ToArray();
		int sink = 0;
		int bank = ball.CellNeighbors[sink][0];
		int mouth = Enumerable.Range(0, before.Length).First(i => i != sink && !ball.CellNeighbors[sink].Contains(i)
			&& !ball.CellNeighbors[bank].Contains(i));
		int delta = ball.CellNeighbors[mouth].First(i => !ball.CellNeighbors[sink].Contains(i)
			&& !ball.CellNeighbors[bank].Contains(i));
		before[sink] = 5;
		before[bank] = 5;
		before[mouth] = 10;
		before[delta] = -1;
		var original = new HydrologyRoutingPlan(ball, before, 0);
		var after = (float[])before.Clone();
		after[bank] = 4;
		after[delta] = 2;
		var final = original.OnCarvedSurface(after);
		var natural = new HydrologyFlowTopology(ball, after, 0);
		Program.True(final.Flow.DepressionCount == natural.DepressionCount && natural.Downstream[sink] == bank
			&& final.Flow.Downstream[sink] < 0 && final.Flow.SinkCount > natural.DepressionCount,
			"自然低点按新高度统计，已选的内流终点应保留");
		Program.True(original.Flow.IsOcean[delta] && !final.Flow.IsOcean[delta]
			&& final.Flow.Downstream[mouth] == delta && final.Flow.Downstream[delta] == natural.Downstream[delta],
			"三角洲出露后应按新岸线重新确定下游");
		Program.True(original.LandUpstreamFirst.ToArray().SequenceEqual(Enumerable.Range(0, before.Length)
			.Where(i => before[i] > 0).OrderByDescending(i => before[i])), "仅陆格按高度降序排列，同高保持格序");
	}

	internal static void AccumulatesSeasonalRunoff()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		int count = ball.CellIds.Length;
		int outlet = Enumerable.Range(0, count).First(i => ball.CellDirs[i].Y > 0.8f);
		var heights = Enumerable.Repeat(3f, count).ToArray();
		int sea = ball.CellNeighbors[outlet][0];
		heights[sea] = 0;
		heights[outlet] = 1;
		int source = ball.CellNeighbors[outlet].First(i => i != sea && !ball.CellNeighbors[sea].Contains(i));
		heights[source] = 2;
		var plan = new HydrologyRoutingPlan(ball, heights, 0);
		var regions = Enumerable.Repeat(new TerrainRegion(Landform.Plain, ElevationLevel.Lowland), count).ToArray();
		var terrain = new ClassifiedTerrain(TerrainFacts.FromOwnedHeight(ball, heights, 0), regions);
		var wet = new CellClimate(TemperatureLevel.Warm, RainfallLevel.Abundant, ThermalSeason.Seasonal, RainSeason.Monsoon);
		var cells = Enumerable.Repeat(wet with { Rainfall = RainfallLevel.Minimal }, count).ToArray();
		cells[source] = wet;
		cells[outlet] = wet;
		var winterCells = (CellClimate[])cells.Clone();
		var rivers = RegionalRunoff.Route(ball, terrain, new ClimateFacts(terrain, cells), plan, default);
		Program.True(rivers.Downstream[source] == outlet && rivers.Downstream[outlet] == sea, "支流入干流再入海");
		double expected = (ball.ExactCellAreasKm2[source] + ball.ExactCellAreasKm2[outlet]) * 210 / 1e6;
		Program.True(Math.Abs(rivers.RunoffAccumKm3[outlet] - expected) < 1e-8 &&
			Math.Abs(rivers.DischargeM3s(outlet) * 365 * 86400 / 1e9 - expected) < expected * 1e-6,
			"干流全年水量等于上游有水地块的面积加权径流之和");
		Program.True(rivers.DischargeM3s(outlet, 7) > rivers.DischargeM3s(outlet, 1) * 4, "季风区夏季丰水");
		winterCells[source] = winterCells[outlet] = wet with { WetSeason = RainSeason.WinterWet };
		var winter = RegionalRunoff.Route(ball, terrain, new ClimateFacts(terrain, winterCells), plan, default);
		Program.True(winter.DischargeM3s(outlet, 7) < winter.DischargeM3s(outlet, 1)
			&& winter.RunoffAccumKm3[outlet] == rivers.RunoffAccumKm3[outlet], "冬雨区改变丰水期，保持年径流");
	}

	internal static void CoastalFloodMatchesAllOceanSeeds()
	{
		var ball = new Ball(1, 1f);
		int count = ball.CellIds.Length;
		var random = new Random(793);
		for (int scenario = 0; scenario < 8; scenario++)
		{
			float seaLevel = scenario - 4;
			var elevation = Enumerable.Range(0, count).Select(_ => (float)random.Next(-3, 3)).ToArray();
			var expected = (float[])elevation.Clone();
			var visited = new bool[count];
			var queue = new PriorityQueue<int, float>();
			for (int cell = 0; cell < count; cell++)
				if (expected[cell] <= seaLevel) { visited[cell] = true; queue.Enqueue(cell, expected[cell]); }
			while (queue.TryDequeue(out int cell, out _))
				foreach (int neighbor in ball.CellNeighbors[cell])
				{
					if (visited[neighbor]) continue;
					visited[neighbor] = true;
					if (expected[neighbor] <= expected[cell])
						expected[neighbor] = expected[cell] + BasinSpillSurface.DescentEpsilonM;
					queue.Enqueue(neighbor, expected[neighbor]);
				}
			var spill = BasinSpillSurface.Build(ball, elevation, seaLevel);
			Program.True(spill.AsSpan().SequenceEqual(expected),
				$"Coastal flooding must reproduce all-ocean seeding at sea level {seaLevel}.");
		}
	}
}
