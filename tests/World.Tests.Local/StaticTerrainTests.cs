using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class StaticTerrainTests
{
	internal static void ArchipelagoSeparatesIslandGroups()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Archipelago, Seed = 123 };
		float wavelength = spec.Terrain.LargeWavelengthKm;
		var islands = StaticTerrainGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional).Terrain.Geometry;
		var areas = new double[islands.FinalLandmassCount];
		for (int i = 0; i < islands.FinalLand.Length; i++)
			if (islands.FinalLand[i]) areas[islands.FinalLandmassId[i]] += ball.ExactCellAreasKm2[i];
		Program.True(areas.Length > 1 && areas.Max() < areas.Sum() * 0.5, "群岛样本不应由单一大陆占据多数陆地");
		Program.True(spec.Terrain.LargeWavelengthKm == wavelength, "群岛生成不得改变调用方的波长配置");
		spec.Layout = ContinentLayout.Auto;
		spec.EarthlikeWeight = spec.ManyContinentsWeight = spec.PangeaWeight = 0;
		spec.ArchipelagoWeight = 1;
		var automatic = StaticTerrainGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional).Terrain.Geometry;
		Program.True(automatic.HeightM.SequenceEqual(islands.HeightM), "自动选中的群岛必须与指定群岛一致");
	}

	internal static void DerivesFactsFromEachFinalSurface()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 };
		spec.Terrain.SeaLevelM = -37f;
		float sea = spec.Terrain.SeaLevelM;
		foreach (var style in new[] { StaticTerrainStyle.FixedCoast, StaticTerrainStyle.Regional })
		{
			var plan = new WorldGenerationPlan(spec, style);
			var candidate = new GeographyFlow(ball, plan, default).Run(GeographyFlow.Candidate).Result.Terrain;
			var standalone = StaticTerrainGenerator.Generate(ball, spec, style: style).Terrain;
			Program.True(standalone.Geometry.HeightM.SequenceEqual(candidate.HeightM)
				&& standalone.Regions.SequenceEqual(candidate.Regions.AsSpan()),
				$"{style} 单独生成应直接使用候选高程与分区");

			var bed = RiverbedShaping.Bind(plan.Settings.Algorithms, spec.Terrain);
			var drained = BasinDrainage.Shape(ball, candidate.HeightM.ToArray(), sea, plan.Settings.Algorithms.Basins.Id == "interior");
			var drainage = HydrologyAlgorithms.BindRouting(plan.Settings.Algorithms.Routing)(ball, drained, sea).ForCarving();
			var carved = ValleyCarver.Carve(drainage, spec.Terrain.PlainsIncisionM, bed.FormAlluvialPlains);
			if (bed.ExtendDeltas)
				RiverDelta.ExtendMouths(ball, drainage.Downstream, drainage.IsOcean, drainage.UpstreamAreaKm2, carved, sea);
			var world = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
			Program.True(!carved.SequenceEqual(standalone.Geometry.HeightM) && carved.SequenceEqual(world.HeightM),
				$"{style} 整图应使用经过盆地疏通和刻谷的高程");
			var land = carved.Select(height => height > sea).ToArray();
			var (labels, count) = GridConnectivity.Components(ball, i => land[i]);
			Program.True(land.SequenceEqual(world.FinalLand)
				&& count == world.FinalLandmassCount && labels.SequenceEqual(world.FinalLandmassId)
				&& GridConnectivity.HopsFrom(ball, i => !land[i]).SequenceEqual(world.FinalDistToCoast)
				&& GridConnectivity.HopsFrom(ball, i => land[i]).SequenceEqual(world.FinalDistToLand)
				&& Enumerable.Range(0, carved.Length).All(i => world.FinalLandFraction[i] ==
					(float)(ball.CellNeighbors[i].Count(j => land[j]) + (land[i] ? 1 : 0)) / (ball.CellNeighbors[i].Length + 1)),
				$"{style} 整图海陆、陆块和岸距必须来自定形后的地表");
		}
	}

	internal static void ReproducesLandAndSea()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 };
		spec.Terrain.VerticalScale = 8f;
		spec.Terrain.SeaLevelM = -37f;
		var (referencePlate, baseline) = MapSamples.BaseSurface(ball, spec);
		var (plate, classified) = StaticTerrainGenerator.Generate(ball, spec);
		var terrain = classified.Geometry;
		var repeated = StaticTerrainGenerator.Generate(ball, spec).Terrain.Geometry;
		Program.True(plate.Facts.PlateOfCell.SequenceEqual(referencePlate.PlateOfCell)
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
		var first = StaticTerrainGenerator.Generate(ball, spec).Terrain.Geometry;
		spec.Terrain.VerticalScale *= 2;
		spec.Terrain.SeaLevelM *= 2;
		var second = StaticTerrainGenerator.Generate(ball, spec).Terrain.Geometry;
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

	internal static void LandformsAndElevationGradesFollowRegionalRelief()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		int count = ball.CellIds.Length;
		var coast = Enumerable.Repeat(400f, count).ToArray();
		var field = new HighlandOps.Field(new float[count], new float[count], new float[count]);
		coast[0] = -10;
		field.PlateauM[1] = 260;
		field.SubsidenceM[2] = 50;
		var (regions, geometry) = World.Logic.TerrainRegions.Generate(ball, coast, field, 0, 10, 42);
		Program.True(regions[0] == default && geometry[0] == -10, "海洋不套用陆地地貌");
		Program.True(regions[1].Form == Landform.Plateau && regions[2].Form == Landform.Basin
			&& regions[1].Elevation > regions[2].Elevation, "同一基底上的隆升与沉降区分高原、盆地");
		float[] edges = [0, 1, 200, 600, 1500, 3000];
		for (int i = 0; i < edges.Length; i++)
			Program.True(World.Logic.TerrainRegions.Level(edges[i]) == (ElevationLevel)i, $"海拔等级下界 {edges[i]}");
	}
}
