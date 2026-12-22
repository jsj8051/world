using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class ContinentalShapeTests
{
	internal static void RegionalGrowthRespectsProvinceBudget()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Seed = 7, Layout = ContinentLayout.Pangea };
		var reference = new PlatePartition(ball, spec.Seed, spec.Plate).Grow(spec.Seed, spec.Plate, spec.Layout, CrustGrowth.Isotropic).Facts;
		var fixedCoast = StaticTerrainGenerator.Generate(ball, spec, style: StaticTerrainStyle.FixedCoast).Plate.Facts;
		var regional = StaticTerrainGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional).Plate.Facts;
		Program.True(reference.Crust.Type.SequenceEqual(fixedCoast.Crust.Type), "固定海岸保留原始陆壳");
		Program.True(reference.PlateOfCell.SequenceEqual(regional.PlateOfCell)
			&& !reference.Crust.Type.SequenceEqual(regional.Crust.Type), "只改变陆壳的形状，保持板块边界");
		var original = reference.Crust.Provinces.Single();
		var current = regional.Crust.Provinces.Single();
		Program.True(original.SeedCell == current.SeedCell && original.CellCount == current.CellCount,
			"盘古陆壳核与生长格数应保持不变");
		var (_, count) = GridConnectivity.Components(ball, i => regional.Crust.Type[i] == CrustType.Continental);
		Program.True(count == 1, "盘古陆壳应从单核连续延伸");
	}

	internal static void ManyContinentsRetainsSeparateLandmasses()
	{
		var ball = new Ball(4, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Seed = 501405, Layout = ContinentLayout.ManyContinents };
		var terrain = StaticTerrainGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional).Terrain.Geometry;
		var area = new double[terrain.FinalLandmassCount];
		for (int i = 0; i < terrain.FinalLand.Length; i++)
			if (terrain.FinalLand[i]) area[terrain.FinalLandmassId[i]] += ball.ExactCellAreasKm2[i];
		Program.True(area.Count(a => a >= 1_000_000) >= 4 && area.Max() < .5 * area.Sum(),
			"多大陆样本不应因狭窄陆桥合并成一块超级大陆");
	}

	internal static void ShelfIslandsStayOffshore()
	{
		var ball = new Ball(4, PlanetGeometry.ProductionRadius);
		const float sea = 35, scale = 14;
		var land = ball.CellDirs.Select(p => p.Y > 0).ToArray();
		var distance = DistanceFieldOps.BoundaryDistanceKm(ball, land, 500);
		var original = ball.CellDirs.Select(p => sea + scale * (p.Y > 0 ? 5 : p.X > 0 ? -2 : -30)).ToArray();
		var coast = (float[])original.Clone();
		// 新岬角进入离岸带。不能仅按原有陆地判断是否相邻。
		for (int i = 0; i < coast.Length; i++)
			if (!land[i] && ball.CellDirs[i].X > .9f && distance[i] < 245) coast[i] = sea + scale;
		var before = (float[])coast.Clone();
		var twice = Array.ConvertAll(coast, h => h * 2);
		ShelfIslands.Raise(ball, 42, original, coast, distance, sea, scale, true);
		ShelfIslands.Raise(ball, 42, Array.ConvertAll(original, h => h * 2), twice, distance, sea * 2, scale * 2, true);

		var raised = new bool[coast.Length];
		for (int i = 0; i < coast.Length; i++)
		{
			if (coast[i] == before[i]) continue;
			raised[i] = true;
			Program.True(before[i] <= sea && before[i] > sea - 12 * scale && coast[i] > sea,
				"只能让浅水陆架出露");
			Program.True(ball.CellNeighbors[i].All(j => before[j] <= sea), "岛和新海岸之间必须留有海格");
		}
		Program.True(twice.SequenceEqual(coast.Select(h => h * 2)), "岛链随海面及垂直倍率一起缩放");
		var islands = new TerrainRegions(ball).Components(raised).ToArray();
		Program.True(islands.Length >= 2 && islands.All(c => c.Length > 1 && c.Sum(i => ball.ExactCellAreasKm2[i]) >= 10_000),
			"陆架上形成多座成片岛屿，并过滤过小的残片");
	}
}
