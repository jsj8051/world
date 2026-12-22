using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class LandformTests
{
	internal static void PlateauSmoothsOnlyItsOwnSurface()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		int count = ball.CellDirs.Length;
		var surface = Enumerable.Repeat(60f, count).ToArray();
		var field = new HighlandOps.Field(new float[count], Enumerable.Repeat(55f, count).ToArray(), new float[count]);
		int edge = ball.CellNeighbors[0][0];
		surface[0] = 67;
		float shift = PlateauRelief.OffsetM(ball, 0, surface, field);
		Program.True(shift < 0 && shift > -7, "台面收缓小凸起并保留起伏");
		surface[0] = 55;
		Program.True(PlateauRelief.OffsetM(ball, 0, surface, field) == 0, "不能把台面内的洼地填平");
		surface[0] = 60;
		surface[edge] = 22;
		field.PlateauM[edge] = 3;
		Program.True(PlateauRelief.OffsetM(ball, 0, surface, field) > 0
			&& PlateauRelief.OffsetM(ball, edge, surface, field) == 0, "凸显台缘，不将崖下低地抬到台面");
		field.MountainM[0] = 100;
		Program.True(PlateauRelief.OffsetM(ball, 0, surface, field) == 0, "山脊不可削成台面");
		field.MountainM[0] = 0;
		surface[edge] = 0;
		Program.True(PlateauRelief.OffsetM(ball, 0, surface, field) == 0, "保留海岸");
	}

	internal static void MountainFloorRespectsSaddles()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		const float sea = 47;
		var height = distance.Select(d => sea + (d switch
		{
			0 => 660f, 1 => 780f, 2 => 1600f, _ => 300f
		})).ToArray();
		var terminals = new bool[height.Length];
		terminals[0] = true;
		int pass = ball.CellNeighbors[0][0];
		int exit = ball.CellNeighbors[pass].First(i => distance[i] == 2);
		height[exit] = sea + 740;
		var original = (float[])height.Clone();
		MountainBasin.WidenFloors(ball, height, terminals, sea);
		Program.True(height[pass] == original[pass] && height[0] == original[0]
			&& !height.Where((h, i) => distance[i] >= 2 && h != original[i]).Any(), "保留通往邻谷的鞍部、盆底和外围山壁");
		Program.True(ball.CellNeighbors[0].Any(i => height[i] > height[0] && height[i] < original[i]),
			"相向山壁之间应有展宽的内倾盆底");
		var open = distance.Select(d => sea + (d switch { 0 => 200f, 1 => 320f, _ => 510f })).ToArray();
		var plain = (float[])open.Clone();
		MountainBasin.WidenFloors(ball, open, terminals, sea);
		Program.True(plain.SequenceEqual(open), "平原洼地不按山间盆地处理");
	}

	internal static void AlluviumFollowsLargeLowlandChannels()
	{
		const float sea = -60, channel = 20, bank = 85;
		float large = AlluvialPlain.BankHeightM(bank, channel, sea, 0, 280_000);
		float small = AlluvialPlain.BankHeightM(bank, channel, sea, 0, 70_000);
		Program.True(channel < large && large < small && small < bank, "干流越大，低岸越平缓，且始终向河槽倾斜");
		Program.True(AlluvialPlain.BankHeightM(bank, channel, sea, 40_000, 280_000) == bank
			&& AlluvialPlain.BankHeightM(bank, channel, sea, 0, 10_000) == bank
			&& AlluvialPlain.BankHeightM(300, channel, sea, 0, 280_000) == 300
			&& AlluvialPlain.BankHeightM(800, 735, sea, 0, 280_000) == 800,
			"保留支流、小溪、峡谷和高山河谷");
	}

	internal static void DeltaNeedsAnOpenShallowShelf()
	{
		var ball = new Ball(4, PlanetGeometry.ProductionRadius);
		const float sea = -37;
		const int mouth = 0;
		int feeder = ball.CellNeighbors[mouth][0];
		int shelf = ball.CellNeighbors[mouth].MaxBy(i => ball.CellDirs[i].DistanceTo(ball.CellDirs[feeder]));
		int opposite = ball.CellNeighbors[shelf].MaxBy(i => ball.CellDirs[i].DistanceTo(ball.CellDirs[mouth]));
		var coast = Enumerable.Repeat(sea - 500f, ball.CellDirs.Length).ToArray();
		foreach (int i in ball.CellNeighbors[feeder]) coast[i] = sea + 250;
		coast[feeder] = sea + 90;
		coast[mouth] = sea + 30;
		coast[shelf] = sea - 18;
		var upstream = new double[coast.Length];
		float[] FormDelta(double area)
		{
			upstream[mouth] = area;
			var result = (float[])coast.Clone();
			var flow = new HydrologyFlowTopology(ball, coast, sea);
			RiverDelta.ExtendMouths(ball, flow.Downstream.AsSpan(), flow.IsOcean.AsSpan(), upstream, result, sea);
			return result;
		}

		var exposed = FormDelta(1_500_000);
		Program.True(exposed[shelf] > sea && exposed[shelf] < coast[mouth] &&
			!exposed.Where((h, i) => i != shelf && h != coast[i]).Any(), "浅滩朝海倾斜，原陆面和深海不动");
		Program.True(FormDelta(60_000).SequenceEqual(coast), "小河不得扩展海岸");
		coast[opposite] = sea + 25;
		Program.True(FormDelta(1_500_000).SequenceEqual(coast), "不能跨越一格海峡连接对岸");
		coast[opposite] = sea - 500;
		coast[mouth] = sea + 130;
		coast[feeder] = sea + 190;
		Program.True(FormDelta(1_500_000).SequenceEqual(coast), "陡崖河口不发育沉积扇");
	}
}
