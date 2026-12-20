using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

internal static class StaticWaterTests
{
	internal static void ShallowSaddleConnectsBasins()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		const float sea = -25;
		var distance = World.Utils.LandMaskOps.HopsFrom(ball, i => i == 0);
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
		var distance = World.Utils.LandMaskOps.HopsFrom(ball, i => i == 0);
		var height = distance.Select(d => sea + 20f * d).ToArray();
		int basin = Array.IndexOf(distance, distance.Max());
		height[basin] = sea + 1;
		var original = (float[])height.Clone();
		var carved = ValleyCarver.Carve(ball, height, sea, 5);
		Program.True(height.SequenceEqual(original) && ValleyCarver.Carve(ball, height, sea, 0).SequenceEqual(height),
			"河谷处理不能改写来源，关闭时原样保留地表");
		Program.True(carved[basin] == height[basin] && ball.CellNeighbors[basin].All(i => carved[i] == height[i]),
			"湖盆底部和岸缘不可下切");
		Program.True(carved.Where((h, i) => h < height[i]).Any(), "汇水坡面应出现河谷");
		CheckValleys(ball, original, carved, sea);
	}

	internal static void RepresentativeYearIsReproducible()
		=> CheckRepresentativeYear(StaticTerrainStyle.FixedCoast);

	internal static void RegionalWorldIsReproducible()
		=> CheckRepresentativeYear(StaticTerrainStyle.Regional);

	static void CheckRepresentativeYear(StaticTerrainStyle style)
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var first = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
		var second = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
		Program.True(first.SculptingRoundIndex == null && first.SourceTimeMa == null && first.Evolution == null,
			"静态地图不应带有地壳演化时间");
		Program.True(first.HeightM.SequenceEqual(second.HeightM)
			&& first.Rivers.Downstream.SequenceEqual(second.Rivers.Downstream)
			&& first.Lakes.VolumeKm3.SequenceEqual(second.Lakes.VolumeKm3)
			&& first.Rivers.MonthlyDischargeM3s.SelectMany(row => row)
				.SequenceEqual(second.Rivers.MonthlyDischargeM3s.SelectMany(row => row)), "重复生成的水系应一致");
		Program.True(first.RiverTopology.RiverCellCount > 0 && first.Lakes.LakeCount > 0,
			"湿润样本应生成有流量的河道与有蓄水的湖泊");
		CheckWater(first);
	}

	internal static void CheckValleys(Ball ball, float[] original, float[] carved, float sea)
	{
		var routing = new HydrologyRoutingPlan(ball, original, sea, useFill: false);
		for (int i = 0; i < original.Length; i++)
		{
			if (carved[i] == original[i]) continue;
			int next = routing.Flow.Downstream[i];
			Program.True(carved[i] > sea && carved[i] < original[i] && next >= 0 && carved[i] > carved[next],
				"下切必须位于陆地并保留下坡出口");
			Program.True(ball.CellNeighbors[i].All(j => routing.Flow.Downstream[j] >= 0),
				"下切不能侵入海岸、湖底或其边缘");
		}
	}

	internal static void CheckWater(WorldFacts facts)
	{
		var rivers = facts.Rivers;
		var elevation = rivers.Routing.RoutingHeightM;
		Program.True(rivers.MonthlyDischargeM3s.Length == 12, "必须发布十二个月断面流量");
		foreach (var month in rivers.MonthlyDischargeM3s)
			Program.True(month.All(q => float.IsFinite(q) && q >= 0), "流量必须有限且非负");
		for (int i = 0; i < elevation.Length; i++)
		{
			int next = rivers.Downstream[i];
			if (!facts.FinalLand[i])
			{
				Program.True(next < 0 && !rivers.IsRiver[i], "海格是终点");
				continue;
			}
			Program.True(elevation[i] == facts.HeightM[i], "静态路由必须与真实河床一致");
			if (next >= 0)
				Program.True(facts.Ball.CellNeighbors[i].Contains(next) && facts.HeightM[next] < facts.HeightM[i],
					"河道须沿相邻格真实地形严格下降");
			else
				Program.True(rivers.DischargeM3s(i) == 0, "封闭盆底不能凭空向外排水");
			Program.True(rivers.IsRiver[i] == (rivers.DischargeM3s(i) >= RiverNetwork.MappedMeanDischargeM3s),
				"河道判定应来自代表年的月流量");
		}
		var system = facts.WaterSystem;
		for (int node = 0; node < system.NodeCount; node++)
		{
			int current = node;
			for (int steps = 0; system.Next[current] >= 0; steps++)
			{
				Program.True(steps < system.NodeCount, "水体连接不能形成环路");
				current = system.Next[current];
			}
			Program.True(system.KindOf[current] != (int)WaterTopology.BodyKind.River, "河系不能无故中断");
		}
		var lakes = facts.Lakes;
		var storage = new double[lakes.LakeCount];
		for (int i = 0; i < elevation.Length; i++)
		{
			int basin = lakes.DepressionIdOf[i];
			if (basin < 0) continue;
			int lake = lakes.LakeOfBasin[basin];
			if (lake < 0) continue;
			double depth = (double)lakes.SurfaceElevationM[lake] - facts.HeightM[i];
			if (depth > 0)
			{
				Program.True(facts.BiomeByCell[i] == null, "被淹格不能发布陆地群系");
				storage[lake] += depth * facts.Ball.ExactCellAreasKm2[i] / 1000;
			}
		}
		for (int i = 0; i < lakes.LakeCount; i++)
		{
			Program.True(double.IsFinite(lakes.VolumeKm3[i]) && lakes.VolumeKm3[i] > 0 && lakes.AreaKm2[i] > 0,
				"湖泊必须有正蓄水和面积");
			int target = system.Next[system.NodeOfLake[i]];
			float level = lakes.SurfaceElevationM[i];
			double tolerance = (MathF.BitIncrement(level) - level) * lakes.AreaKm2[i] / 1000 + 1e-8;
			Program.Near(storage[i], lakes.VolumeKm3[i], tolerance, "以湖面和实际格面积反算蓄水量");
			Program.True((target >= 0) == (lakes.OutletCell[i] >= 0), "湖泊下游须与实际出流一致");
		}
	}
}
