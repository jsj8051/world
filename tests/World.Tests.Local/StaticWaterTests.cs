using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class StaticWaterTests
{
	internal static void InlandRiversEndAtBasinFloors()
	{
		var facts = MapSamples.Generate(1, new WorldSpec { Seed = 69, Layout = ContinentLayout.Earthlike }).Facts;
		Program.True(facts.WaterSystem.SinkCount > 0, "湿润内流区应有河流汇入盆底");
		CheckWater(facts);
	}

	internal static void LowlandDrainageRespectsBasinExtent()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		const float sea = -70;
		Check(50, 220, false, true);
		Check(50, 220, true, false);
		Check(50, 310, false, false);
		Check(800, 220, false, false);

		void Check(float bottom, float rim, bool wide, bool drains)
		{
			// 同一出口高度，浅坡和宽盆地仅在盆底周围两圈的高度上不同。
			var heights = distance.Select(d => sea + (d switch
			{
				0 => bottom,
				1 or 2 => bottom + (wide ? d : 100 + d),
				3 => bottom + rim,
				4 => 10,
				_ => -10
			})).ToArray();
			var original = (float[])heights.Clone();
			var shaped = BasinDrainage.Shape(ball, heights, sea);
			Program.True(original.SequenceEqual(heights), "疏通不得修改输入地表");
			Program.True(shaped.Where((_, i) => distance[i] >= 4).SequenceEqual(
				original.Where((_, i) => distance[i] >= 4)), "不能改变海岸和海底");
			var flow = new HydrologyFlowTopology(ball, shaped, sea);
			int end = 0;
			while (flow.Downstream[end] >= 0) end = flow.Downstream[end];
			Program.True(drains ? flow.IsOcean[end] : end == 0 && shaped[0] == original[0],
				"小洼地应能入海，宽盆地、深盆地及高山盆地应保留内流");
		}
	}

	internal static void HighlandSourcesFeedShallowValleys()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		const float sea = -70;
		// 两圈山地之间留一条低谷，谷地通过外圈鞍部接海。
		int pass = ball.CellNeighbors[0][0];
		int exit = ball.CellNeighbors[pass].First(i => distance[i] == 2);
		Check(600, 270, false);
		Check(1250, 270, true);
		Check(1250, 650, false);

		void Check(float ridge, float sill, bool drains)
		{
			var height = distance.Select(d => sea + (d switch
			{
				0 => 50, 1 or 2 => ridge, 3 => 80, 4 => sill, 5 => 10, _ => -10
			})).ToArray();
			height[pass] = sea + 60;
			height[exit] = sea + 70;
			var original = (float[])height.Clone();
			var spill = BasinSpillSurface.Build(ball, height, sea);
			var deposits = ForelandDeposits.Shape(ball, height, spill, sea);
			Program.True(drains ? deposits[0] > height[0] && deposits[0] < spill[0] : deposits.SequenceEqual(height),
				"只有高地汇入的浅谷应被部分抬升");
			var shaped = BasinDrainage.Shape(ball, height, sea);
			Program.True(original.SequenceEqual(height), "不能改写输入地形");
			for (int i = 0; i < shaped.Length; i++)
				if (original[i] == sea + ridge || distance[i] >= 5)
					Program.True(shaped[i] == original[i], "山体、海岸和海底应保持不变");
			var flow = new HydrologyFlowTopology(ball, shaped, sea);
			int end = 0;
			while (flow.Downstream[end] >= 0) end = flow.Downstream[end];
			Program.True(drains ? flow.IsOcean[end] : end == 0, "抬升后的浅谷应顺坡入海，其余宽盆地应保持内流");
		}
	}

	internal static void FoothillSupplyVariesWithElevation()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		float Deposit(float sourceM, float floorM)
		{
			var height = distance.Select(d => d switch
			{
				0 => floorM, 1 or 2 => floorM + 10, 3 => floorM + 180, 4 => 10, _ => -10
			}).ToArray();
			foreach (int i in ball.CellNeighbors[0].Take(2)) height[i] = sourceM;
			var spill = BasinSpillSurface.Build(ball, height, 0);
			return ForelandDeposits.Shape(ball, height, spill, 0)[0] - floorM;
		}
		float middle = Deposit(750, 30);
		Program.True(Deposit(600, 30) == 0 && middle > 0 && middle < Deposit(900, 30),
			"同一谷底的堆积量应随山麓高度逐步增加");
		Program.True(Deposit(650, 640) == 0, "不能把洼地内部的山麓高度算成上游供给");
	}

	internal static void SlopingValleySharesOneOutlet()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		// 内圈谷底向同一处倾斜。若只按距海格数选择出口，每个谷底格都会单独切开外圈。
		var height = distance.Select(d => d switch { 0 => 80f, 2 => 120f, 3 => 10f, _ => -10f }).ToArray();
		int lowest = ball.CellNeighbors[0][0];
		foreach (int i in ball.CellNeighbors[0])
			height[i] = 20 + 0.1f * (float)SpatialScale.DistanceKm(ball.CellDirs[i], ball.CellDirs[lowest]);

		var shaped = BasinDrainage.Shape(ball, height, 0);
		var cuts = Enumerable.Range(0, height.Length).Where(i => distance[i] == 2 && shaped[i] < height[i]).ToArray();
		Program.True(cuts.Length == 1 && ball.CellNeighbors[lowest].Contains(cuts[0]),
			"等高盆缘应在靠近最低谷底处只切出一个出口");
		var flow = new HydrologyFlowTopology(ball, shaped, 0);
		foreach (int i in ball.CellNeighbors[0])
		{
			int end = i;
			while (flow.Downstream[end] >= 0) end = flow.Downstream[end];
			Program.True(flow.IsOcean[end], "谷底各处应沿实际河床排入海洋");
		}
	}

	internal static void ShallowSaddleConnectsBasins()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		const float sea = -25;
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		int saddle = ball.CellNeighbors[0][0];
		int second = ball.CellNeighbors[saddle].First(i => distance[i] == 2);
		var height = distance.Select(d => d > 3 ? sea : 500f).ToArray();
		height[0] = 20;
		height[saddle] = 100;
		height[second] = 50;
		var joined = BasinDrainage.Shape(ball, height, sea);
		var flow = new HydrologyFlowTopology(ball, joined, sea);
		Program.True(joined[0] == 20 && flow.Downstream[0] == -1 && flow.Downstream[second] == saddle
			&& flow.Downstream[saddle] == 0, "浅洼应通过鞍部排入相邻深盆");
		Program.True(joined.Where((_, i) => distance[i] >= 3).SequenceEqual(height.Where((_, i) => distance[i] >= 3)),
			"不能抬高海底或切开岸线");
		height[saddle] = 400;
		var separate = BasinDrainage.Shape(ball, height, sea);
		var divided = new HydrologyFlowTopology(ball, separate, sea);
		Program.True(divided.Downstream[second] < 0 && divided.Downstream[0] < 0
			&& separate[second] == 50 && separate[0] == 20, "深盆之间的高鞍部不可挖穿");
	}

	internal static void ValleyHasDownhillOutlet()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		const float sea = 37f;
		// 同心坡面在一格海洋处汇合，另一侧留有一个深盆地。
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		var height = distance.Select(d => sea + 20f * d).ToArray();
		int basin = Array.IndexOf(distance, distance.Max());
		height[basin] = sea + 1;
		var original = (float[])height.Clone();
		var drainage = new HydrologyRoutingPlan(ball, height, sea).ForCarving();
		var carved = ValleyCarver.Carve(drainage, 5, false);
		Program.True(height.SequenceEqual(original) && ValleyCarver.Carve(drainage, 0, false).SequenceEqual(height),
			"河谷处理不能改写来源，关闭时原样保留地表");
		Program.True(carved[basin] == height[basin] && ball.CellNeighbors[basin].All(i => carved[i] == height[i]),
			"内流盆底及其边缘不可下切");
		Program.True(carved.Where((h, i) => h < height[i]).Any(), "汇水坡面应出现河谷");
		CheckValleys(ball, original, carved, sea);
	}

	internal static void FixedCoastWorldIsReproducible()
		=> CheckReproducibility(StaticTerrainStyle.FixedCoast);

	internal static void RegionalWorldIsReproducible()
		=> CheckReproducibility(StaticTerrainStyle.Regional);

	static void CheckReproducibility(StaticTerrainStyle style)
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var first = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
		var second = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
		Program.True(first.HeightM.SequenceEqual(second.HeightM)
			&& first.Rivers.Downstream.SequenceEqual(second.Rivers.Downstream)
			&& first.WaterSystem.Next.SequenceEqual(second.WaterSystem.Next)
			&& first.Rivers.RunoffAccumKm3.SequenceEqual(second.Rivers.RunoffAccumKm3)
			&& first.Rivers.SeasonalRunoffKm3.SequenceEqual(second.Rivers.SeasonalRunoffKm3), "重复生成的水系应一致");
		Program.True(first.RiverTopology.RiverCellCount > 0, "湿润样本应生成有流量的河道");
		CheckWater(first);
	}

	internal static void CheckValleys(Ball ball, float[] original, float[] carved, float sea, bool regional = false)
	{
		var routing = regional ? HydrologyRoutingPlan.ForRiverValleys(ball, original, sea)
			: new HydrologyRoutingPlan(ball, original, sea);
		for (int i = 0; i < original.Length; i++)
		{
			if (carved[i] == original[i]) continue;
			int next = routing.Flow.Downstream[i];
			Program.True(carved[i] > sea && carved[i] < original[i] && next >= 0 && carved[i] > carved[next],
				"下切必须位于陆地并保留下坡出口");
			Program.True(ball.CellNeighbors[i].All(j => routing.Flow.Downstream[j] >= 0),
				"下切不能侵入海岸、盆底或其边缘");
		}
	}

	internal static void CheckWater(WorldFacts facts)
	{
		var rivers = facts.Rivers;
		var elevation = facts.HeightM;
		Program.True(facts.Lakes.LakeCount == 0 && facts.Lakes.LakeOfBasin.Length == facts.Basins.BasinCount
			&& facts.Lakes.LakeOfBasin.All(id => id == -1) && facts.WaterSystem.LakeNodeCount == 0
			&& facts.WaterSystem.NodeOfLake.Length == 0, "新地图只保留空湖泊索引");
		Program.True(facts.EnvironmentByCell.All(cell => cell.Terrain != Landform.Lake),
			"新地图不能有湖面地貌");
		for (int i = 0; i < elevation.Length; i++)
		{
			double sum = 0;
			for (int month = 1; month <= 12; month++)
			{
				double flow = rivers.DischargeM3s(i, month);
				Program.True(double.IsFinite(flow) && flow >= 0, "流量必须有限且非负");
				sum += flow;
			}
			Program.Near(sum / 12, rivers.DischargeM3s(i), 1e-8, "月流量均值与年径流一致");
			int next = rivers.Downstream[i];
			if (!facts.FinalLand[i])
			{
				Program.True(next < 0 && !rivers.IsRiver[i], "海格是终点");
				continue;
			}
			Program.True(facts.EnvironmentByCell[i].Koppen.HasValue, "内流盆地在内的所有陆格应保留柯本区");
			if (next >= 0)
				Program.True(facts.Ball.CellNeighbors[i].Contains(next) && facts.HeightM[next] < facts.HeightM[i],
					"河道须沿相邻格真实地形严格下降");
			else
				Program.True(rivers.DischargeM3s(i) == 0, "封闭盆底不能凭空向外排水");
			if (rivers.IsRiver[i])
			{
				Program.True(facts.EnvironmentByCell[i].Koppen != null &&
					rivers.DischargeM3s(i) >= RiverNetwork.MappedMeanDischargeM3s, "河道必须有来水且位于陆地");
				Program.True(next >= 0 && (rivers.IsRiver[next] || !facts.FinalLand[next]
					|| rivers.Downstream[next] < 0), "河道不能在陆地中途消失");
			}
		}
		Program.True(rivers.SinkCount == Enumerable.Range(0, elevation.Length)
			.Count(i => facts.FinalLand[i] && rivers.Downstream[i] < 0), "封闭终点计数必须来自最终流向");
		var system = facts.WaterSystem;
		for (int cell = 0; cell < elevation.Length; cell++)
		{
			int node = system.NodeOfRiverCell[cell];
			if (!rivers.IsRiver[cell])
			{
				Program.True(node == -1, "非河格不属于河系");
				continue;
			}
			int next = facts.RiverTopology.DownstreamRiver[cell];
			Program.True(node >= 0 && system.KindOf[node] == (int)WaterTopology.BodyKind.River
				&& (next < 0 ? system.RefOf[node] == cell : node == system.NodeOfRiverCell[next]),
				"河系编号须沿支流连续传播至对应河口");
		}
		foreach (int outlet in facts.RiverTopology.Outlets)
		{
			int river = system.NodeOfRiverCell[outlet];
			int target = system.Next[river];
			int terminal = facts.Basins.TerminalCell[outlet];
			Program.True(target >= 0 && system.Next[target] == -1, "河系必须直接连接终点");
			if (facts.Basins.TerminatesAtOcean[outlet])
				Program.True(target == system.OceanNode && system.ViaCell[river] == rivers.Downstream[terminal],
					"外流河系必须连接到入海格");
			else
				Program.True(system.KindOf[target] == (int)WaterTopology.BodyKind.EndorheicSink
					&& system.RefOf[target] == facts.Basins.BasinId[outlet] && system.ViaCell[river] == terminal
					&& rivers.Downstream[terminal] < 0 && !rivers.IsRiver[terminal], "内流河系必须在对应的陆地盆底结束");
		}
	}
}
