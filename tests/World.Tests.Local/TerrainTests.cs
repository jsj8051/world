using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

static class TerrainTests
{
	internal static void ErosionKeepsInputs()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var land = ball.CellDirs.Select(v => v.Y > 0).ToArray();
		var relief = ball.CellDirs.Select(v => Math.Max(0f, v.Y * 900f)).ToArray();
		var original = (float[])relief.Clone();
		const float deposition = 0.25f;
		var spec = new TerrainSpec { MountainDetailAmount = 0, ErosionSteps = 0, ErosionDeposition = deposition };
		var unchanged = ErosionOps.Build(ball, 42, spec, land, relief);
		Program.True(unchanged.SequenceEqual(original), "关闭细化与侵蚀应保留原始抬升");

		spec.ErosionSteps = 4;
		var eroded = ErosionOps.Build(ball, 42, spec, land, relief);
		Program.True(eroded.All(h => float.IsFinite(h) && h >= 0f), "侵蚀不能削穿基底");
		Program.True(eroded.Sum(h => (double)h) < original.Sum(h => (double)h), "有出口的坡面应有物质流失");
		spec.ErosionDeposition = 0;
		var withoutSediment = ErosionOps.Build(ball, 42, spec, land, relief);
		Program.True(!eroded.SequenceEqual(withoutSediment), "开启沉积应改变排水路径上的高度");
		spec.ErosionDeposition = deposition;
		Program.True(ErosionOps.Build(ball, 42, spec, land, relief).SequenceEqual(eroded), "排水计算受上次生成影响");
		Program.True(relief.SequenceEqual(original), "排水计算修改了输入抬升");
	}

	internal static void InitialTerrainDoesNotAnticipateMotion()
	{
		var ball = new Ball(2, 2);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var (moving, initial) = MapSamples.BaseSurface(ball, spec);
		spec.Plate.MinSpeed = spec.Plate.MaxSpeed = 0;
		spec.Terrain.MountainPeakM = spec.Terrain.OldMountainHeightM = spec.Terrain.HillsHeightM = 0;
		spec.Terrain.PlateauShieldHeightM = spec.Terrain.RiftShoulderHeightM = spec.Terrain.RiftDepthM = 0;
		spec.Terrain.ErosionSteps = 0;
		spec.Terrain.PlainsIncisionM = 0;
		var (still, baseline) = MapSamples.BaseSurface(ball, spec);
		Program.True(moving.PlateOfCell.SequenceEqual(still.PlateOfCell) && moving.Crust.Type.SequenceEqual(still.Crust.Type)
			&& moving.Boundary.EdgeMotion.Any(speed => speed != 0) && still.Boundary.EdgeMotion.All(speed => speed == 0),
			"对照组只改变运动与构造参数，保留相同的板块和地壳");
		Program.True(initial.HeightM.SequenceEqual(baseline.HeightM) && initial.FinalLand.SequenceEqual(baseline.FinalLand),
			"造山前的海陆基底应独立于运动与构造参数");
		Program.True(initial.FinalLand.Any(land => land) && initial.FinalLand.Any(land => !land),
			"基础地表保留陆海分布");
	}

	public static void FreeboardRisesInland()
	{
		var spec = new TerrainSpec { FreeboardSpanKm = 2000f, FreeboardLiftM = 12f };
		var margin = new ContinentalMargin(new[] { 0f, 500f, 1000f, 2200f }, new float[4], 50f, -5f);
		Program.Near(margin.FreeboardAt(spec, 0), 0, 1e-5, "海陆交界没有额外抬升");
		Program.Near(margin.FreeboardAt(spec, 1), 1.875, 1e-5, "陆侧四分之一处按 smoothstep 抬升");
		Program.Near(margin.FreeboardAt(spec, 2), 6, 1e-5, "斜坡中点取一半");
		Program.Near(margin.FreeboardAt(spec, 3), 12, 1e-5, "斜坡之外取满值");
	}

	public static void FreeboardGoesSilent()
	{
		var ball = new Ball(1, 2);
		var spec = new TerrainSpec { FreeboardSpanKm = 2000f, FreeboardLiftM = 0 };
		var continental = ball.CellDirs.Select(dir => dir.Y > 0).ToArray();
		var margin = ContinentalMargin.Build(ball, 42, spec, continental);
		int land = Array.IndexOf(continental, true);
		Program.True(margin.FreeboardAt(spec, land) == 0, "关闭抬升高度");
		spec.FreeboardLiftM = 12;
		Program.True(margin.FreeboardAt(spec, land) > 0, "真实陆壳边缘应有抬升");
		spec.FreeboardSpanKm = 0;
		Program.True(margin.FreeboardAt(spec, land) == 0, "关闭抬升跨度");
	}

	public static void UniformCrustHasNoMargin()
	{
		var ball = new Ball(1, 2);
		var spec = new TerrainSpec { AbyssHillLargeM = 0, AbyssHillFineM = 0, OceanSmoothPasses = 0 };
		var continental = new bool[ball.CellDirs.Length];
		var margin = ContinentalMargin.Build(ball, 42, spec, continental);
		Program.True(margin == null, "全洋壳没有大陆边缘");
		var depth = OceanDepthOps.Build(ball, 42, spec, continental, -235f, margin);
		Program.True(depth.All(h => h == -235f), "无大陆架或丘陵时使用海盆基准高度");
		Array.Fill(continental, true);
		Program.True(ContinentalMargin.Build(ball, 42, spec, continental) == null, "全陆壳没有大陆边缘");
	}

	public static void FreeboardRejectsWrongMaskLength()
	{
		var ball = new Ball(1, 2);
		Program.Throws(() => ContinentalMargin.Build(ball, 42, new TerrainSpec(), new bool[2]), "陆壳掩码长度不符");
	}

	public static void ContinentalMarginMeetsAtTheCrustBoundary()
	{
		var margin = new ContinentalMargin(new[] { 0f, 0f, 500f, 500f }, new[] { 1f, 1f, .6f, 1.5f }, 50f, -5f);
		var spec = new TerrainSpec { ShelfDeepestM = -10, SlopeSpanKm = 500, SlopeBottomM = -175 };
		Program.Near(margin.JoinLand(0, 35), -5, 1e-5, "陆侧向共同接缝高程收拢");
		Program.Near(margin.ShelfHeight(1, 800, spec, -200), -5, 1e-5, "海侧向同一接缝高程收拢");
		Program.True(margin.JoinLand(2, 35) > margin.JoinLand(3, 35)
			&& margin.ShelfHeight(2, 800, spec, -200) < margin.ShelfHeight(3, 800, spec, -200),
			"局部宽度同时改变陆岸过渡与大陆架宽度");
	}

	public static void InlandShallowsFillToTheirLowestRim()
	{
		var ball = new Ball(0, 2f);
		const float sea = 100;
		var height = Enumerable.Repeat(sea + 200, ball.CellIds.Length).ToArray();
		var crust = Enumerable.Repeat(CrustType.Continental, height.Length).ToArray();
		int ocean = 0, inlet = ball.CellNeighbors[ocean][0];
		height[ocean] = sea - 1000;
		crust[ocean] = CrustType.Oceanic;
		height[inlet] = sea - 20;

		int shallow = Enumerable.Range(1, height.Length - 1).First(cell => CanSeparate(cell)
			&& ball.CellNeighbors[cell].Any(CanSeparate));
		int shallowNeighbor = ball.CellNeighbors[shallow].First(CanSeparate);
		height[shallow] = sea - 300;
		height[shallowNeighbor] = sea - 200;
		int deep = Enumerable.Range(1, height.Length - 1).First(CanSeparate);
		height[deep] = sea - 600;
		int rim = ball.CellNeighbors[shallow].First(cell => height[cell] > sea);
		height[rim] = sea + 15;

		InitialInlandSeaOps.Fill(ball, height, crust, sea);
		Program.True(height[shallow] == height[rim] && height[shallowNeighbor] == height[rim],
			"浅海填到最低出口，可沿出口排水");
		Program.True(height[inlet] == sea - 20 && height[deep] == sea - 600,
			"通海的浅水与封闭深盆地保留");

		bool CanSeparate(int cell) => height[cell] > sea && ball.CellNeighbors[cell].All(neighbor => height[neighbor] > sea);
	}
}
