using System;
using System.Linq;
using World.Data;
using World.Data.Maps;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class ClimateBoundaryTests
{
	internal static void HydrologyWithoutClassificationOrCirculation()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		const StaticTerrainStyle style = StaticTerrainStyle.Regional;
		var flow = new GeographyFlow(ball, new WorldGenerationPlan(spec, style), default);
		var water = flow.Run(GeographyFlow.Water).Result;
		var climate = water.Climate;
		Program.True(flow.Record.Steps.All(step => step.Output is not ("biomes" or "circulation")),
			"水文目标的实际步骤不含环流和分类");

		var full = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
		Program.True(water.Rivers.IsRiver.Any(r => r) && water.Rivers.IsRiver.SequenceEqual(full.Rivers.IsRiver)
			&& water.Rivers.Downstream.SequenceEqual(full.Rivers.Downstream)
			&& water.Basins.BasinId.SequenceEqual(full.Basins.BasinId), "独立判源、河道和流域与整图一致");
		Program.True(water.Rivers.RunoffAccumKm3.SequenceEqual(full.Rivers.RunoffAccumKm3)
			&& water.Rivers.SeasonalRunoffKm3.SequenceEqual(full.Rivers.SeasonalRunoffKm3),
			"没有分类与环流时，全年和季节径流逐格一致");
		for (int i = 0; i < climate.Count; i++)
		{
			var cell = full.EnvironmentByCell[i];
			Program.True(climate[i] == new CellClimate(cell.Temperature, cell.Rainfall, cell.Seasons, cell.WetSeason),
				"组合查询保留四项气候等级");
			for (int m = 0; m <= 12; m++)
				Program.True(water.Rivers.DischargeM3s(i, m) == full.Rivers.DischargeM3s(i, m), "各月流量一致");
		}
	}

	internal static void RainfallChangesOnlyRunoffOnFixedSurface()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		int n = ball.CellIds.Length;
		var height = new float[n];
		height[0] = 10;
		var regions = new TerrainRegion[n];
		regions[0] = new TerrainRegion(Landform.Plain, ElevationLevel.Lowland);
		var terrain = new ClassifiedTerrain(TerrainFacts.FromOwnedHeight(ball, height, 0), regions);
		var routing = new HydrologyRoutingPlan(ball, height, 0);
		var directions = routing.Flow.Downstream.ToArray();
		var original = height.ToArray();
		RiverNetwork WithRain(RainfallLevel rainfall)
		{
			var cells = new CellClimate[n];
			cells[0] = new CellClimate(TemperatureLevel.Warm, rainfall, ThermalSeason.Stable, RainSeason.Even);
			return HydrologyPipeline.Generate(ball, terrain, 0, new ClimateFacts(terrain, cells), routing, RegionalRunoff.Route, default).Rivers;
		}
		var dry = WithRain(RainfallLevel.Minimal);
		var wet = WithRain(RainfallLevel.Abundant);
		Program.True(dry.RunoffAccumKm3[0] == 0 && wet.RunoffAccumKm3[0] == ball.ExactCellAreasKm2[0] * 210 / 1e6
			&& dry.DischargeM3s(0) == 0 && wet.DischargeM3s(0) > 0, "暖平原由极旱切到丰雨后按 210 mm 产生径流");
		Program.True(height.SequenceEqual(original) && terrain.Regions[0].Form == Landform.Plain
			&& directions.SequenceEqual(dry.Downstream) && directions.SequenceEqual(wet.Downstream)
			&& directions.SequenceEqual(routing.Flow.Downstream), "切换降水不改变地形和路由");
	}

	internal static void ClassificationUsesFinalWaterSurface()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		int n = ball.CellIds.Length;
		var height = Enumerable.Repeat(10f, n).ToArray();
		height[0] = 0;
		height[1] = 9;
		var basins = Enumerable.Repeat(-1, n).ToArray();
		basins[1] = basins[2] = 0;
		var lakes = new LakeState
		{
			DepressionIdOf = ReadOnlyColumn.Own(basins), LakeOfBasin = ReadOnlyColumn.Own(new[] { 0 }),
			BasinIdOf = ReadOnlyColumn.Own(new[] { 0 }), SurfaceElevationM = ReadOnlyColumn.Own(new[] { 10f }),
		};
		var surface = new SurfaceMap(TerrainFacts.FromHeight(ball, height, 0), lakes, 0);
		var terrain = new ClassifiedTerrain(surface.Terrain, new TerrainRegion[n]);
		var climate = new ClimateFacts(terrain, Enumerable.Repeat(new CellClimate(TemperatureLevel.Hot,
			RainfallLevel.Abundant, ThermalSeason.Stable, RainSeason.Monsoon), n).ToArray());
		var biomes = KoppenRegions.ClassifySurface(surface, climate, default);
		Program.True(biomes[0] == null && biomes[1] == null && biomes[2] == BiomeType.TropicalMonsoon
			&& biomes[3] == biomes[2], "同一气候下海面与湖面留空，等高湖岸和干陆正常分类");
	}

	internal static void SavedClassificationDoesNotDriveWater()
	{
		var world = MapSamples.Generate(2, new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 }).Facts;
		var map = GeographySnapshotCapture.Capture(world, Guid.NewGuid(), "分类", "", DateTimeOffset.UnixEpoch, "tests");
		var cells = map.Environment.Cells.ToArray();
		int river = world.Rivers.IsRiver.AsSpan().IndexOf(true);
		var replacement = cells[river].Koppen == BiomeType.IceCap ? BiomeType.HotSteppe : BiomeType.IceCap;
		cells[river] = cells[river] with { Koppen = replacement };
		var changed = new GeographySnapshot(map.Manifest, map.Grid, map.Terrain, map.Surface, map.Tectonics,
			new EnvironmentSnapshot(cells, map.Environment.Circulation), map.Hydrology, map.QueryIndex);
		var restored = ImportedWorldFactsFactory.Build(changed).Facts;
		Program.True(restored.EnvironmentByCell.SequenceEqual(cells)
			&& world.EnvironmentByCell[river].Koppen != replacement, "读档保留独立分类，原世界不变");
		Program.True(restored.Rivers.IsRiver.SequenceEqual(world.Rivers.IsRiver)
			&& restored.Rivers.RunoffAccumKm3.SequenceEqual(world.Rivers.RunoffAccumKm3)
			&& restored.Rivers.SeasonalRunoffKm3.SequenceEqual(world.Rivers.SeasonalRunoffKm3)
			&& restored.WaterAccessByCell.SequenceEqual(world.WaterAccessByCell), "只换柯本分类不影响河网、流量和取水");
	}

	internal static void MonthlyFlowIsIndependentOfDisplayGrades()
	{
		var rivers = new RiverNetwork
		{
			Downstream = ReadOnlyColumn.Own(new[] { 1, -1 }), RunoffAccumKm3 = ReadOnlyColumn.Own(new[] { 10d, 0 }),
			SeasonalRunoffKm3 = ReadOnlyColumn.Own(new[] { 4d, 0 }),
		};
		var cell = new CellEnvironment(Landform.Plain, ElevationLevel.Lowland, TemperatureLevel.Mild,
			RainfallLevel.Moderate, ThermalSeason.Continental, RainSeason.Monsoon, null);
		int[] temperatures = [3, 1, 1, 2, 3, 4, 5, 5, 5, 4, 3, 2, 1];
		int[] rainfall = [3, 0, 1, 2, 3, 4, 5, 6, 5, 4, 3, 2, 1];
		double[] volumes = [10, 6, 6.52, 8, 10, 12, 13.48, 14, 13.48, 12, 10, 8, 6.52];
		for (int month = 0; month <= 12; month++)
		{
			int south = month == 0 ? 0 : (month + 5) % 12 + 1;
			Program.True((int)EnvironmentRules.Viewing.TemperatureAt(cell, month, true) == temperatures[month]
				&& (int)EnvironmentRules.Viewing.TemperatureAt(cell, month, false) == temperatures[south]
				&& (int)EnvironmentRules.Viewing.RainfallAt(cell, month, true) == rainfall[month]
				&& (int)EnvironmentRules.Viewing.RainfallAt(cell, month, false) == rainfall[south], "两半球月度展示分别取整");
			Program.Near(rivers.DischargeM3s(0, month), volumes[month] * 1e9 / (365 * 86400d), 1e-5,
				"流量直接使用连续季节分量，独立于等级取整和截断");
		}
		Program.Throws(() => EnvironmentRules.Viewing.TemperatureAt(cell, -1, false), "气温拒绝非法月份");
		Program.Throws(() => rivers.DischargeM3s(0, 13), "流量拒绝非法月份");
	}
}
