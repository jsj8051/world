using System;
using System.Threading;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>游戏采用的 18 类柯本分区。等级只能表达典型生态组合，不能反推仪器观测阈值。</summary>
internal static class KoppenRegions
{
	internal delegate BiomeFacts Classifier(SurfaceMap surface, ClimateFacts climate, CancellationToken token);

	internal static Classifier Bind(AlgorithmChoice choice)
	{
		const string step = "生态/柯本分类";
		return choice.RequireVersionOne(step) switch
		{
			"koppen" => ClassifySurface,
			"annual" => (surface, climate, token) => ClassifyCore(surface, climate, token, false),
			_ => throw choice.Unknown(step),
		};
	}

	internal static BiomeFacts ClassifySurface(SurfaceMap surface, ClimateFacts climate, CancellationToken token)
		=> ClassifyCore(surface, climate, token, true);

	static BiomeFacts ClassifyCore(SurfaceMap surface, ClimateFacts climate, CancellationToken token, bool seasonal)
	{
		ArgumentNullException.ThrowIfNull(climate);
		if (surface.Terrain != climate.Terrain.Geometry)
			throw new ArgumentException("分类地表与气候的地形来源不一致", nameof(surface));
		var koppen = new BiomeType?[surface.Count];
		BackgroundParallelism.ForRanges(surface.Count, 1024, token, (start, end) =>
		{
			for (int i = start; i < end; i++)
			{
				if (surface[i].IsWater) continue;
				var cell = climate[i];
				koppen[i] = Classify(cell.Temperature, cell.Rainfall,
					seasonal ? cell.Seasons : ThermalSeason.Stable, seasonal ? cell.WetSeason : RainSeason.Even);
			}
		});
		return new BiomeFacts(surface, climate, koppen);
	}

	internal static BiomeType Classify(TemperatureLevel heat, RainfallLevel rain, ThermalSeason seasons, RainSeason wet)
	{
		int summer = (int)heat + (int)seasons;
		int winter = (int)heat - (int)seasons;
		if (summer == 0) return BiomeType.IceCap;
		if (summer <= 2) return BiomeType.Tundra;
		bool warm = heat >= TemperatureLevel.Warm;
		bool dry = rain <= RainfallLevel.Scarce;
		if (rain == RainfallLevel.Minimal || dry && warm)
			return warm ? BiomeType.HotDesert : BiomeType.ColdDesertKoppen;
		if (dry || rain == RainfallLevel.Limited && heat >= TemperatureLevel.Mild)
			return warm ? BiomeType.HotSteppe : BiomeType.ColdSteppe;

		if (winter >= (int)TemperatureLevel.Warm)
		{
			if (wet == RainSeason.Monsoon && rain >= RainfallLevel.Abundant) return BiomeType.TropicalMonsoon;
			// 普通夏雨区的旱季只下降一级，全年仍然充沛时保留雨林。
			if (wet == RainSeason.Even && rain >= RainfallLevel.Abundant
				|| wet == RainSeason.SummerWet && rain >= RainfallLevel.Plentiful)
				return BiomeType.TropicalRainforest;
			return BiomeType.TropicalSavanna;
		}
		if (winter <= (int)TemperatureLevel.Cold)
		{
			if (summer <= 3) return BiomeType.Subarctic;
			if (wet == RainSeason.Monsoon) return BiomeType.ContinentalDry;
			return summer >= 5 ? BiomeType.ContinentalHot : BiomeType.ContinentalWarm;
		}
		if (wet == RainSeason.WinterWet)
			return summer >= 5 ? BiomeType.MediterraneanHot : BiomeType.MediterraneanCool;
		if (summer < 5) return BiomeType.Oceanic;
		return wet == RainSeason.Monsoon ? BiomeType.MonsoonSubtropical : BiomeType.HumidSubtropical;
	}
}
