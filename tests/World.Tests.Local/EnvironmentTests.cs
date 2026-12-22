using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.Data.Maps;
using World.Logic;

namespace World.Tests;

internal static class EnvironmentTests
{
	internal static void KoppenGradesDistinguishRainSeasons()
	{
		var types = new HashSet<BiomeType>();
		foreach (var heat in Enum.GetValues<TemperatureLevel>())
		foreach (var rain in Enum.GetValues<RainfallLevel>())
		foreach (var seasons in Enum.GetValues<ThermalSeason>())
		foreach (var wet in Enum.GetValues<RainSeason>())
			types.Add(KoppenRegions.Classify(heat, rain, seasons, wet));
		Program.True(types.Count == 18 && types.SetEquals(Enum.GetValues<BiomeType>()), "十八类生态气候均可从等级得到");

		static BiomeType Wet(TemperatureLevel t, ThermalSeason s, RainSeason w) =>
			KoppenRegions.Classify(t, RainfallLevel.Abundant, s, w);
		Program.True(Wet(TemperatureLevel.Hot, ThermalSeason.Stable, RainSeason.Even) == BiomeType.TropicalRainforest
			&& Wet(TemperatureLevel.Hot, ThermalSeason.Stable, RainSeason.Monsoon) == BiomeType.TropicalMonsoon
			&& Wet(TemperatureLevel.Hot, ThermalSeason.Stable, RainSeason.SummerWet) == BiomeType.TropicalSavanna,
			"热带按全年湿润、强季风及夏雨区分 Af、Am、Aw");
		Program.True(KoppenRegions.Classify(TemperatureLevel.Hot, RainfallLevel.Plentiful,
			ThermalSeason.Stable, RainSeason.SummerWet) == BiomeType.TropicalRainforest, "普通夏雨区旱季仍湿润时应为雨林");
		Program.True(Wet(TemperatureLevel.Warm, ThermalSeason.Seasonal, RainSeason.Monsoon) == BiomeType.MonsoonSubtropical
			&& Wet(TemperatureLevel.Warm, ThermalSeason.Seasonal, RainSeason.WinterWet) == BiomeType.MediterraneanHot
			&& Wet(TemperatureLevel.Mild, ThermalSeason.Continental, RainSeason.Monsoon) == BiomeType.ContinentalDry,
			"根据冬夏温差和雨季区分 Cwa、Csa、Dwa");
		Program.True(KoppenRegions.Classify(TemperatureLevel.Frigid, RainfallLevel.Minimal,
			ThermalSeason.Stable, RainSeason.Even) == BiomeType.IceCap, "极地干燥仍是冰原");
	}

	internal static void MonthlyGradesRespectHemisphereAndBounds()
	{
		var cell = new CellEnvironment(Landform.Plain, ElevationLevel.Lowland, TemperatureLevel.Hot,
			RainfallLevel.Abundant, ThermalSeason.Continental, RainSeason.Monsoon, BiomeType.MonsoonSubtropical);
		Program.True(EnvironmentRules.Viewing.TemperatureAt(cell, 0, true) == cell.Temperature && EnvironmentRules.Viewing.RainfallAt(cell, 0, false) == cell.Rainfall,
			"全年模式直接取地块等级");
		Program.True(EnvironmentRules.Viewing.TemperatureAt(cell, 7, true) == TemperatureLevel.Scorching
			&& EnvironmentRules.Viewing.RainfallAt(cell, 7, true) == RainfallLevel.Extreme
			&& EnvironmentRules.Viewing.RainfallAt(cell, 1, true) < cell.Rainfall, "夏季上限封顶，冬季干燥");
		for (int month = 1; month <= 12; month++)
		{
			int opposite = (month + 5) % 12 + 1;
			Program.True(EnvironmentRules.Viewing.TemperatureAt(cell, month, true) == EnvironmentRules.Viewing.TemperatureAt(cell, opposite, false)
				&& EnvironmentRules.Viewing.RainfallAt(cell, month, true) == EnvironmentRules.Viewing.RainfallAt(cell, opposite, false), "南北半球的丰枯期相差半年");
		}
		var dry = cell with { Temperature = TemperatureLevel.Cold, Rainfall = RainfallLevel.Minimal, Koppen = BiomeType.ColdDesertKoppen };
		Program.True(EnvironmentRules.Viewing.TemperatureAt(dry, 1, true) == TemperatureLevel.Frigid && EnvironmentRules.Viewing.RainfallAt(dry, 1, true) == RainfallLevel.Minimal,
			"严冬与极旱时等级不能溢出");
		Program.True(EnvironmentRules.Viewing.Soil(dry) == SoilFertility.Barren && EnvironmentRules.Viewing.FreshWater(dry, WaterAccess.Perennial) > EnvironmentRules.Viewing.FreshWater(dry, WaterAccess.Seasonal)
			&& EnvironmentRules.Viewing.FreshWater(dry, WaterAccess.Seasonal) > EnvironmentRules.Viewing.FreshWater(dry, WaterAccess.None), "干旱区河流提供淡水");
		Program.Throws(() => EnvironmentRules.Viewing.RainfallAt(cell, 13, true), "非法月份不能读取降水等级");
	}

	internal static void AnnualWindMatchesMonthlyVectorsAndSpeeds()
	{
		var wind = MapSamples.Generate(1, new WorldSpec()).Facts.Wind;
		foreach (var kind in Enum.GetValues<WindKind>())
		{
			var set = wind.Get(kind);
			var july = set.VectorsAt(7);
			var annual = set.VectorsAt(0);
			Program.True(ReferenceEquals(july, set.VectorsAt(7)), "按月查询应复用已经计算的风层");
			for (int cell = 0; cell < annual.Length; cell++)
			{
				var sum = Godot.Vector3.Zero;
				float speed = 0;
				for (int month = 1; month <= 12; month++)
				{
					var vector = set.VectorsAt(month)[cell];
					sum += vector;
					speed += vector.Length();
				}
				Program.True(annual[cell] == sum / 12 && set.SpeedAt(0, cell) == speed / 12,
					"年合成方向和年均标量风速应分别按月矢量和模长计算");
			}
		}
	}

	internal static void CirculationFollowsSavedGeography()
	{
		var source = MapSamples.Generate(1, new WorldSpec { Layout = ContinentLayout.Earthlike }).Facts;
		var snapshot = GeographySnapshotCapture.Capture(source, Guid.NewGuid(), "环流", "", DateTimeOffset.UnixEpoch, "tests");
		var restored = ImportedWorldFactsFactory.Build(snapshot).Facts;
		Program.True(source.OceanCurrentDirection.SequenceEqual(restored.OceanCurrentDirection)
			&& source.OceanCurrentWarmth.SequenceEqual(restored.OceanCurrentWarmth)
			&& source.OceanCurrentStrength.SequenceEqual(restored.OceanCurrentStrength),
			"保存后的分级环境可以重建相同洋流");
		foreach (var kind in Enum.GetValues<WindKind>())
			Program.True(source.Wind.Get(kind).Annual.SequenceEqual(restored.Wind.Get(kind).Annual), "保存后风向一致");
		Program.True(source.OceanCurrentStrength.Any(v => v > 0), "海洋存在环流");
		for (int i = 0; i < source.FinalLand.Length; i++)
			if (source.FinalLand[i]) Program.True(source.OceanCurrentStrength[i] == 0 && source.OceanCurrentWarmth[i] == 0,
				"陆地不产生洋流");
	}

	internal static void ClimateControlsChangeRegionsWithoutMovingCoasts()
	{
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var regular = MapSamples.Generate(2, spec).Facts;
		var land = regular.EnvironmentByCell.Where(cell => cell.Koppen.HasValue).ToArray();
		Program.True(land.Any(cell => cell.Koppen == BiomeType.TropicalMonsoon)
			&& land.Any(cell => cell.WetSeason == RainSeason.WinterWet), "类地样本应有季风与冬雨分区");
		spec.Climate.MonsoonStrength = 0;
		var still = MapSamples.Generate(2, spec).Facts;
		Program.True(still.EnvironmentByCell.All(cell => cell.WetSeason != RainSeason.Monsoon
			&& cell.Koppen is not (BiomeType.TropicalMonsoon or BiomeType.MonsoonSubtropical or BiomeType.ContinentalDry))
			&& still.FinalLand.SequenceEqual(regular.FinalLand), "关闭季风后不应出现季风型气候，海岸线保持不变");
		spec.Climate.TemperatureOffset = 1;
		spec.Climate.RainfallOffset = 1;
		spec.Climate.ObliquityDeg = 0;
		var warmer = MapSamples.Generate(2, spec).Facts;
		Program.True(warmer.EnvironmentByCell.All(cell => cell.Seasons == ThermalSeason.Stable && cell.WetSeason == RainSeason.Even),
			"零倾角没有季节反转");
		for (int i = 0; i < regular.FinalLand.Length; i++)
		{
			var a = still.EnvironmentByCell[i];
			var b = warmer.EnvironmentByCell[i];
			Program.True(b.Elevation == a.Elevation && b.Rainfall >= a.Rainfall && b.Temperature >= a.Temperature,
				"温暖湿润预设不降低任何地块的温度与降水等级，也不改变海拔等级");
		}
	}
}
