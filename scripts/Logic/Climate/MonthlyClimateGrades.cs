using System;
using World.Data;

namespace World.Logic;

/// <summary>按本地季节推导月度展示等级。月份 0 直接取全年等级。</summary>
internal static class MonthlyClimateGrades
{
	internal static TemperatureLevel TemperatureAt(TemperatureLevel temperature, ThermalSeason seasons,
		int month, bool northern)
	{
		if (month == 0) return temperature;
		int offset = (int)MathF.Round((int)seasons * SeasonalCycle.SummerPhase(month, northern));
		return (TemperatureLevel)ClimateGrades.Clamp((int)temperature + offset);
	}

	internal static RainfallLevel RainfallAt(RainfallLevel rainfall, RainSeason wetSeason,
		int month, bool northern)
	{
		if (month == 0) return rainfall;
		float contrast = wetSeason switch
		{
			RainSeason.SummerWet => 1.4f, RainSeason.Monsoon => 2.6f, RainSeason.WinterWet => -1.8f, _ => 0,
		};
		int offset = (int)MathF.Round(contrast * SeasonalCycle.SummerPhase(month, northern));
		return (RainfallLevel)ClimateGrades.Clamp((int)rainfall + offset);
	}
}
