using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

internal static class StaticTerrainTests
{
	internal static void ReproducesLandAndSea()
	{
		var simulation = new WorldGenSimulation(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 };
		spec.Terrain.VerticalScale = 8f;
		spec.Terrain.SeaLevelM = -37f;
		var (referencePlate, baseline) = simulation.PrepareInitialSurface(spec, default);
		var (plate, terrain) = StaticTerrainGenerator.Generate(simulation.Ball, spec);
		var repeated = StaticTerrainGenerator.Generate(simulation.Ball, spec).Terrain;
		Program.True(plate.PlateOfCell.SequenceEqual(referencePlate.PlateOfCell)
			&& terrain.HeightM.SequenceEqual(repeated.HeightM), "同种子板块与静态高程应可复现");
		Program.True(terrain.FinalLand.SequenceEqual(baseline.FinalLand)
			&& terrain.FinalLandmassId.SequenceEqual(baseline.FinalLandmassId)
			&& terrain.FinalDistToCoast.SequenceEqual(baseline.FinalDistToCoast)
			&& terrain.FinalDistToLand.SequenceEqual(baseline.FinalDistToLand), "海岸与陆块应一致");
		Program.True(terrain.HeightM.All(float.IsFinite)
			&& terrain.HeightM.Where((_, i) => !baseline.FinalLand[i])
				.SequenceEqual(baseline.HeightM.Where((_, i) => !baseline.FinalLand[i])), "海底原样保留");
		Program.True(terrain.HeightM.Max() > baseline.HeightM.Max(), "静态造山应抬升山峰");
	}

	internal static void RespectsHeightUnits()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Earthlike };
		spec.Plate.MinSpeed = spec.Plate.MaxSpeed = 0;
		spec.Terrain.VerticalScale = 10f;
		spec.Terrain.SeaLevelM = 30f;
		var first = StaticTerrainGenerator.Generate(ball, spec).Terrain;
		spec.Terrain.VerticalScale *= 2;
		spec.Terrain.SeaLevelM *= 2;
		var second = StaticTerrainGenerator.Generate(ball, spec).Terrain;
		Program.True(first.FinalLand.Any(v => v) && first.FinalLand.SequenceEqual(second.FinalLand),
			"无汇聚时陆地仍存在，等比例缩放不改变海岸");
		for (int i = 0; i < first.HeightM.Length; i++)
			if (first.FinalLand[i])
				Program.Near(second.HeightM[i], 2 * first.HeightM[i], 0.01, "陆地高度只乘一次垂直倍率");
	}

	internal static void RejectsUnsupportedInputs()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = (ContinentLayout)int.MaxValue };
		Program.Throws(() => StaticTerrainGenerator.Generate(ball, spec), "不应静默替换指定布局");
		spec.Layout = ContinentLayout.Earthlike;
		try { StaticTerrainGenerator.Generate(ball, spec, new CancellationToken(true)); }
		catch (OperationCanceledException) { return; }
		throw new Exception("已取消的生成不应返回地图");
	}

	internal static void PreservesExistingBasin()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		int count = ball.CellIds.Length;
		var height = Enumerable.Repeat(1f, count).ToArray();
		var land = Enumerable.Repeat(true, count).ToArray();
		var plateau = new float[count];
		foreach (int i in ball.CellNeighbors[0]) plateau[i] = 150f;
		var field = new HighlandOps.Field(new float[count], plateau, new float[count]);

		height[0] = 2f;
		var newHollow = ContinentalReliefComposer.Build(ball, 42, height, land, field, 0, 1);
		Program.True(height[0] == 2f && ball.CellNeighbors[0].Any(i => newHollow[i] < newHollow[0]),
			"新围出的单格洼地应有出口，原始高度保持不变");
		height[0] = 0.5f;
		var basin = ContinentalReliefComposer.Build(ball, 42, height, land, field, 0, 1);
		Program.True(ball.CellNeighbors[0].All(i => basin[0] < basin[i]), "已有盆地不应被强制填平");
	}
}
