using System;
using System.Linq;
using System.Reflection;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;
using World.Utils.H3;
using static World.Tests.Program;

namespace World.Tests;

internal static class GeographyQueryTests
{
	static void AssertDeferred(WorldFacts facts)
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		var queries = typeof(WorldFacts).GetField("_overlays", flags).GetValue(facts);
		var ocean = (Lazy<OceanCurrentModel>)queries.GetType().GetField("_ocean", flags).GetValue(queries);
		foreach (var kind in Enum.GetValues<WindKind>())
		{
			var frames = (Lazy<WindFrame>[])typeof(WindSet).GetField("_frames", flags).GetValue(facts.Wind.Get(kind));
			True(frames.All(frame => !frame.IsValueCreated), "生成和读档不提前计算风场");
		}
		_ = facts.Wind.Low.VectorsAt(3);
		True(!ocean.IsValueCreated, "单独请求风场不计算洋流");
	}

	internal static void Circulation()
	{
		var grid = new Ball(1, 2);
		foreach (var id in new[] { "regional", "zonal" })
		{
			var rule = new AlgorithmChoice(id);
			var spec = new WorldSpec { Algorithms = new() { Circulation = rule } };
			var facts = StaticWorldGenerator.Generate(grid, spec, style: StaticTerrainStyle.Regional).Facts;
			var map = WorldPublicationTests.Capture(facts);
			var restored = ImportedWorldFactsFactory.Build(map, viewingRule: rule).Facts;
			var standard = ImportedWorldFactsFactory.Build(map).Facts;
			True(restored.Generation == null && restored.CirculationAlgorithm == rule && facts.CirculationAlgorithm == rule
				&& standard.CirculationAlgorithm.Id == "regional" && standard.EnvironmentByCell.SequenceEqual(facts.EnvironmentByCell),
				"查看规则独立绑定，保留环境而不猜测生成选择");
			AssertDeferred(facts);
			AssertDeferred(restored);
			foreach (var kind in Enum.GetValues<WindKind>())
			for (int m = 0; m <= 12; m++)
				True(facts.Wind.Get(kind).VectorsAt(m).SequenceEqual(restored.Wind.Get(kind).VectorsAt(m)),
					$"{id} 的 {kind} 第 {m} 月风场不一致");
			True(facts.OceanCurrentDirection.SequenceEqual(restored.OceanCurrentDirection)
				&& facts.OceanCurrentStrength.SequenceEqual(restored.OceanCurrentStrength)
				&& facts.OceanCurrentWarmth.SequenceEqual(restored.OceanCurrentWarmth), "重建洋流必须一致");
			if (id == "zonal")
				True(!standard.Wind.Low.VectorsAt(1).SequenceEqual(restored.Wind.Low.VectorsAt(1)), "纬向环流没有区域季风");
			Throws(() => ImportedWorldFactsFactory.Build(map, viewingRule: new("absent")), "未知查看规则不得回退");
		}
	}

	internal static void Queries()
	{
		var session = new GeographySession(new Ball(1, 2));
		var regional = session.Generate(new WorldSpec());
		var dry = session.Generate(new WorldSpec { Algorithms = new()
			{ Monthly = new("annual"), Soil = new("rain-fed"), Supply = new("rain-fed") } });
		True(regional.EnvironmentByCell == dry.EnvironmentByCell && regional.HeightM == dry.HeightM,
			"更换派生评价复用同一份地形和环境");
		var cell = new CellEnvironment(Landform.Plain, ElevationLevel.Lowland, TemperatureLevel.Mild, RainfallLevel.Moderate,
			ThermalSeason.Continental, RainSeason.Monsoon, BiomeType.MonsoonSubtropical);
		for (int m = 0; m <= 12; m++)
		foreach (bool north in new[] { false, true })
		{
			True(regional.Rules.TemperatureAt(cell, m, north) == EnvironmentRules.Viewing.TemperatureAt(cell, m, north)
				&& dry.Rules.RainfallAt(cell, m, north) == cell.Rainfall && dry.Rules.TemperatureAt(cell, m, north) == cell.Temperature
				&& regional.Rules.RainfallAt(cell, m, north) == EnvironmentRules.Viewing.RainfallAt(cell, m, north),
				"交错查询只使用本次绑定规则");
		}
		True(regional.Rules.Soil(cell) == SoilFertility.Rich && dry.Rules.Soil(cell) == SoilFertility.Average
			&& regional.Rules.FreshWater(cell, WaterAccess.Perennial) == WaterSupply.Rich
			&& dry.Rules.FreshWater(cell, WaterAccess.Perennial) == WaterSupply.Moderate, "土壤和供水规则互不污染");
		foreach (int m in new[] { -1, 13 })
		{
			Throws(() => dry.Rules.TemperatureAt(cell, m, true), "年值策略也拒绝非法月份");
			Throws(() => regional.Rules.RainfallAt(cell, m, false), "降雨拒绝非法月份");
			Throws(() => regional.Rivers.DischargeM3s(0, m), "流量拒绝非法月份");
			Throws(() => dry.Wind.Low.SpeedAt(m, 0), "风速拒绝非法月份");
			Throws(() => dry.Wind.Surface.VectorsAt(m), "风场拒绝非法月份");
		}
	}

	internal static void Aggregation()
	{
		foreach (int res in new[] { 1, 3 })
		{
			var grid = new Ball(res, 2);
			var layer = CoarseLayer.ForClimate(grid);
			var land = ReadOnlyColumn.Own(Enumerable.Range(0, grid.CellIds.Length).Select(i => i % 3 == 0).ToArray());
			var fraction = RegionalGeography.LandFractionByCount(new ClimateGrid(grid, land), layer);
			if (res == 1)
			{
				True(Enumerable.Range(0, land.Count).All(i => layer.CoarseOfCell[i] == i && fraction[i] == (land[i] ? 1 : 0)),
					"低分辨率保留原格序和陆地掩码");
				continue;
			}
			var groups = Enumerable.Range(0, land.Count).GroupBy(i => H3.CellToParent(grid.CellIds[i], 2)).OrderBy(g => g.Key).ToArray();
			True(layer.Count == groups.Length, "父格数量");
			for (int p = 0; p < layer.Count; p++)
				True(groups[p].All(i => layer.CoarseOfCell[i] == p)
					&& fraction[p] == (float)groups[p].Count(i => land[i]) / groups[p].Count(), "按细格数量汇总陆地比例");
		}
	}
}
