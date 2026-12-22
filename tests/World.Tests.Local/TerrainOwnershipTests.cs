using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class TerrainOwnershipTests
{
	internal static void HeightAloneDeterminesLandAndDistances()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		const float sea = 17;
		var height = Enumerable.Repeat(sea, ball.CellIds.Length).ToArray();
		var ocean = TerrainFacts.FromHeight(ball, height, sea);
		Program.True(ocean.FinalLandmassCount == 0 && ocean.FinalLand.All(v => !v)
			&& ocean.FinalLandmassId.All(v => v == -1) && ocean.NearestLandmassId.All(v => v == -1)
			&& ocean.FinalDistToCoast.All(v => v == 0) && ocean.FinalDistToLand.All(v => v == -1)
			&& ocean.FinalLandFraction.All(v => v == 0), "等于海平面时全海，无陆块和到陆地的路径");

		var continent = TerrainFacts.FromHeight(ball, Enumerable.Repeat(sea + 1, height.Length).ToArray(), sea);
		Program.True(continent.FinalLandmassCount == 1 && continent.FinalLand.All(v => v)
			&& continent.FinalLandmassId.All(v => v == 0) && continent.NearestLandmassId.All(v => v == 0)
			&& continent.FinalDistToCoast.All(v => v == -1) && continent.FinalDistToLand.All(v => v == 0)
			&& continent.FinalLandFraction.All(v => v == 1), "全陆只有一个陆块且不存在海岸");

		var islands = (float[])height.Clone();
		int second = Array.FindIndex(GridConnectivity.HopsFrom(ball, i => i == 0), hops => hops >= 3);
		islands[0] = islands[second] = MathF.BitIncrement(sea);
		var terrain = TerrainFacts.FromHeight(ball, islands, sea);
		Program.True(terrain.FinalLandmassCount == 2 && terrain.FinalLandmassId[0] == 0
			&& terrain.FinalLandmassId[second] == 1
			&& terrain.FinalDistToLand.SequenceEqual(GridConnectivity.HopsFrom(ball, i => i == 0 || i == second))
			&& terrain.FinalDistToCoast.SequenceEqual(GridConnectivity.HopsFrom(ball, i => i != 0 && i != second)),
			"分离岛屿独立编号，双向岸距与独立搜索一致");
	}

	internal static void ShorelineChangesOnlyReclassifyCrossings()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		var height = new float[ball.CellIds.Length];
		var original = new TerrainRegion[height.Length];
		int emerged = ball.CellNeighbors[0][0];
		int submerged = ball.CellNeighbors[0][1];
		var mountains = new TerrainRegion(Landform.MountainRange, ElevationLevel.VeryHigh);
		original[0] = original[submerged] = mountains;
		height[0] = 5;
		height[emerged] = 1;
		var final = ClassifiedTerrain.AfterCarving(TerrainFacts.FromHeight(ball, height, 0), original);
		Program.True(final.Regions[0] == mountains && final.Regions[submerged] == default
			&& final.Regions[emerged] == new TerrainRegion(Landform.Plain, ElevationLevel.Lowland),
			"保留下切山谷原等级，沉没格归海，新出露格归低地平原");
		Program.True(original[emerged] == default && original[submerged] == mountains,
			"岸线修正不能回写候选地貌");
	}

	internal static void ShapingPreservesCandidateAndPriorResults()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		const StaticTerrainStyle style = StaticTerrainStyle.Regional;
		var plan = new WorldGenerationPlan(spec, style);
		var candidate = new GeographyFlow(ball, plan, default).Run(GeographyFlow.Candidate).Result.Terrain;
		var heights = candidate.HeightM.ToArray();
		var regions = candidate.Regions.ToArray();
		ClassifiedTerrain Shape()
		{
			var choices = plan.Settings.Algorithms;
			float sea = spec.Terrain.SeaLevelM;
			var drained = BasinDrainage.Shape(ball, candidate.HeightM.ToArray(), sea, choices.Basins.Id == "interior");
			var route = HydrologyAlgorithms.BindRouting(choices.Routing)(ball, drained, sea);
			return TerrainPipeline.Shape(ball, candidate, route, sea, spec.Terrain.PlainsIncisionM,
				RiverbedShaping.Bind(choices, spec.Terrain), default).Terrain;
		}
		var first = Shape();
		var firstHeight = first.Geometry.HeightM.ToArray();
		var firstRegions = first.Regions.ToArray();
		var repeated = Shape();
		Program.True(firstHeight.SequenceEqual(repeated.Geometry.HeightM) && repeated.Regions.SequenceEqual(firstRegions)
			&& !first.Regions.Overlaps(repeated.Regions) && !first.Regions.Overlaps(candidate.Regions.AsSpan()),
			"同一候选地形可重复定形，分区内容一致且独立");
		spec.Terrain.SeaLevelM = 100;
		var raisedSea = Shape();
		Program.True(raisedSea.Geometry.SeaLevelM == 100 && first.Geometry.SeaLevelM == candidate.SeaLevelM
			&& !raisedSea.Regions.SequenceEqual(firstRegions), "重定形绑定新海平面并保留原有海平面和分区");
		Program.True(candidate.HeightM.SequenceEqual(heights) && candidate.Regions.SequenceEqual(regions)
			&& first.Geometry.HeightM.SequenceEqual(firstHeight) && first.Regions.SequenceEqual(firstRegions),
			"再次定形不得修改候选或已交付的高程与分区");
	}

	internal static void WaterAndAccessAreIndependentOfClimate()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		int n = ball.CellIds.Length;
		const int lake = 0;
		int shore = ball.CellNeighbors[lake][0], ocean = ball.CellNeighbors[lake][1];
		int river = Array.FindIndex(GridConnectivity.HopsFrom(ball, i => i == lake), hops => hops >= 3);
		var height = Enumerable.Repeat(12f, n).ToArray();
		height[ocean] = 2;
		height[lake] = 6;
		height[shore] = 10;
		var terrain = TerrainFacts.FromHeight(ball, height, 2);
		var basins = Enumerable.Repeat(-1, n).ToArray();
		basins[lake] = basins[shore] = 1;
		basins[river] = 0;
		var lakes = new LakeState
		{
			DepressionIdOf = ReadOnlyColumn.Own(basins), LakeOfBasin = ReadOnlyColumn.Own(new[] { -1, 0 }),
			BasinIdOf = ReadOnlyColumn.Own(new[] { 1 }), SurfaceElevationM = ReadOnlyColumn.Own(new[] { 10f }),
		};
		var surface = new SurfaceMap(terrain, lakes, 2);
		Program.True(surface[ocean] == new CellSurface(SurfaceKind.Ocean, 0)
			&& surface[lake] == new CellSurface(SurfaceKind.Lake, -4)
			&& surface[shore] == new CellSurface(SurfaceKind.Land, 8)
			&& !surface[river].IsWater, "海、湖、等高湖岸和河床按各自水面判定");

		var mapped = new bool[n];
		mapped[river] = true;
		var runoff = new double[n];
		runoff[river] = 1;
		var rivers = new RiverNetwork
		{
			IsRiver = ReadOnlyColumn.Own(mapped), RunoffAccumKm3 = ReadOnlyColumn.Copy(runoff),
			SeasonalRunoffKm3 = ReadOnlyColumn.Own(runoff),
		};
		var access = FreshWaterAccess.Build(ball, surface, rivers);
		Program.True(access[ocean] == WaterAccess.None && access[lake] == WaterAccess.Perennial
			&& access[shore] == WaterAccess.Perennial && access[river] == WaterAccess.Seasonal
			&& ball.CellNeighbors[river].All(i => access[i] == WaterAccess.Seasonal),
			"湖岸可取常年淡水，季节河及邻近陆格可取季节淡水，海面不接受邻格供水");
	}
}
