using System;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class RiverFormTests
{
	internal static void SplitChannelKeepsTheSameCurve()
	{
		Vector3[] anchors =
		{
			Vector3.Up, new Vector3(0.01f, 1, 0).Normalized(),
			new Vector3(0.015f, 1, 0.00866f).Normalized(), new Vector3(0.025f, 1, 0.00866f).Normalized()
		};
		RiverPresentationSpline.Sample(anchors, null, null, out var continuous, out _);
		RiverPresentationSpline.Sample(anchors[..2], null, anchors[2], out var first, out _);
		RiverPresentationSpline.Sample(anchors[1..], anchors[0], null, out var second, out _);
		Program.True(first[^1].IsEqualApprox(anchors[1]) && second[0] == anchors[1],
			"分段河线必须在同一交汇点接合");
		Program.True(continuous.SequenceEqual(first.Concat(second.Skip(1))),
			"交汇点两侧分开采样应复现整条主流的曲线");
		float angle = (first[^1] - first[^2]).AngleTo(second[1] - second[0]);
		Program.True(angle < RiverPresentationSpline.TurnAt(anchors, 1) * 0.6f, "主流不能在交汇处重现网格折角");
	}

	internal static void CoastalCreekJoinsOnlyALowerEstablishedMouth()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		const float sea = -70;
		int mouth = Enumerable.Range(0, ball.CellIds.Length).First(i => ball.CellNeighbors[i].Length == 6);
		var neighbors = ball.CellNeighbors[mouth];
		int creek = neighbors[0];
		// 小溪外侧临海，大河口背后有一片高地。两者都直接毗邻同一海格。
		var heights = Enumerable.Repeat(sea + 500, ball.CellIds.Length).ToArray();
		foreach (int j in ball.CellNeighbors[creek])
			if (j != mouth && !neighbors.Contains(j)) heights[j] = sea - 20;
		heights[neighbors.First(j => ball.CellNeighbors[creek].Contains(j))] = sea - 20;
		heights[mouth] = sea + 2;
		heights[creek] = sea + 35;
		var initial = new HydrologyFlowTopology(ball, heights, sea);
		Program.True(initial.IsOcean[initial.Downstream[creek]] && initial.IsOcean[initial.Downstream[mouth]],
			"对照地形应有两个独立入海口");
		var routed = HydrologyRoutingPlan.ForRiverValleys(ball, heights, sea).Flow;
		Program.True(routed.Downstream[creek] == mouth && routed.IsOcean[routed.Downstream[mouth]],
			"邻近的低岸小溪应汇入具有上游来水的大河口");
		foreach (float altitude in new[] { 2f, 1f, 350f })
		{
			heights[creek] = sea + altitude;
			var flow = HydrologyRoutingPlan.ForRiverValleys(ball, heights, sea).Flow;
			Program.True(flow.IsOcean[flow.Downstream[creek]], "小溪不能走平坡、逆坡或在陡岸绕向邻河");
		}
	}

	internal static void ConfluencesPreserveDrainageAndDownhillOrder()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		const float sea = 26;
		int branch = Enumerable.Range(0, ball.CellIds.Length).First(i => ball.CellNeighbors[i].Length == 6);
		var distance = GridConnectivity.HopsFrom(ball, i => i == branch);
		int plain = ball.CellNeighbors[branch][0];
		int channel = ball.CellNeighbors[branch].First(i => ball.CellNeighbors[plain].Contains(i));
		// 两个相邻出口。较低的平地没有其他来水，另一条河槽从侧面接纳高地来水。
		var heights = distance.Select(d => sea + (d < 5 ? 500f : 50f)).ToArray();
		foreach (int j in ball.CellNeighbors[plain])
			if (distance[j] == 2) heights[j] = sea - 10;
		heights[branch] = sea + 35;
		heights[plain] = sea + 2;
		heights[channel] = sea + 4;
		var original = (float[])heights.Clone();
		var bed = GenerationPresets.Expand(StaticTerrainStyle.Regional, new());
		var lowest = bed with { Routing = HydrologyAlgorithms.LowestNeighbor };
		var direct = HydrologyAlgorithms.BindRouting(lowest.Routing)(ball, heights, sea);
		var raw = direct.Flow;
		var plan = HydrologyAlgorithms.BindRouting(bed.Routing)(ball, heights, sea);
		var simpleBed = ValleyCarver.Carve(direct.ForCarving(), 5, lowest.Alluvium.Id == "bank");
		var joinedBed = ValleyCarver.Carve(plan.ForCarving(), 5, bed.Alluvium.Id == "bank");
		Program.True(direct.OnCarvedSurface(simpleBed).Flow.Downstream[branch] == plain
			&& plan.OnCarvedSurface(joinedBed).Flow.Downstream[branch] == channel,
			"只切换选路方式，同一刻谷算法分别保留两条已选河床");
		var next = plan.Flow.Downstream;
		var ocean = raw.IsOcean.ToArray();
		Program.True(raw.Downstream[branch] == plain && next[branch] == channel,
			"两条路径都下坡时，支流应优先汇入邻近的既有河槽");
		foreach (int i in plan.LandUpstreamFirst.ToArray().Reverse())
		{
			int old = raw.Downstream[i];
			ocean[i] = old >= 0 && ocean[old];
			if (next[i] == old) continue;
			int target = next[i];
			Program.True(ocean[i] && target >= 0 && ocean[target] && !raw.IsOcean[target]
				&& ball.CellNeighbors[i].Contains(target) && heights[i] > heights[target],
				"内流区必须保留原流向，外流支流只能汇入更低的相邻外流河槽");
		}
		Program.True(original.SequenceEqual(heights) && plan.Flow.ElevationM.SequenceEqual(original), "汇流不能填洼或修改地形");
		Program.True(next.SequenceEqual(HydrologyRoutingPlan.ForRiverValleys(ball, heights, sea).Flow.Downstream),
			"同一地形应复现相同的汇流路径");
	}

	internal static void GentleBasinMarginsHoldWaterWithoutLoweringTheRim()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		const float sea = -25;
		var heights = distance.Select(d => sea + (d switch
		{
			0 => 50, 1 => 60, 2 => 500, 3 => 10, _ => -20
		})).ToArray();
		int steep = ball.CellNeighbors[0][0];
		heights[steep] = sea + 170;
		var shaped = BasinDrainage.Shape(ball, heights, sea);
		Program.True(heights[0] == shaped[0] && shaped[steep] == heights[steep] &&
			shaped.Where((_, i) => distance[i] >= 2).SequenceEqual(heights.Where((_, i) => distance[i] >= 2)),
			"展宽盆底应保留最低点、陡岸、盆缘和海岸");
		var flow = new HydrologyFlowTopology(ball, shaped, sea);
		Program.True(flow.Downstream[0] < 0 && ball.CellNeighbors[0].Where(i => i != steep).All(i =>
			shaped[0] < shaped[i] && shaped[i] < heights[i] && flow.Downstream[i] == 0),
			"缓岸可变浅，但应保持朝向同一深盆底的下坡");
	}
}
