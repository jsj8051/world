using System;
using World.Data;

namespace World.Logic;

/// <summary>只读查询规则。离开世界快照的环境值需要显式传入查询规则。</summary>
public sealed class EnvironmentRules
{
	readonly Func<TemperatureLevel, ThermalSeason, int, bool, TemperatureLevel> _temperature;
	readonly Func<RainfallLevel, RainSeason, int, bool, RainfallLevel> _rain;
	readonly Func<Landform, RainfallLevel, BiomeType?, SoilFertility> _soil;
	readonly Func<Landform, RainfallLevel, WaterAccess, WaterSupply> _supply;

	internal static EnvironmentRules Viewing { get; } = new(new("seasonal"), new("regional"), new("regional"));

	internal EnvironmentRules(AlgorithmChoice monthly, AlgorithmChoice soil, AlgorithmChoice supply)
	{
		switch (monthly.RequireVersionOne("气候/月度查询"))
		{
			case "seasonal":
				_temperature = MonthlyClimateGrades.TemperatureAt;
				_rain = MonthlyClimateGrades.RainfallAt;
				break;
			case "annual":
				_temperature = static (level, _, _, _) => level;
				_rain = static (level, _, _, _) => level;
				break;
			default: throw monthly.Unknown("气候/月度查询");
		}
		_soil = soil.RequireVersionOne("地表/土壤") switch
		{
			"regional" => SurfaceResources.Soil,
			"rain-fed" => SurfaceResources.RainFedSoil,
			_ => throw soil.Unknown("地表/土壤"),
		};
		_supply = supply.RequireVersionOne("地表/供水") switch
		{
			"regional" => SurfaceResources.FreshWater,
			"rain-fed" => static (terrain, rainfall, _) => SurfaceResources.FreshWater(terrain, rainfall, WaterAccess.None),
			_ => throw supply.Unknown("地表/供水"),
		};
	}

	public TemperatureLevel TemperatureAt(CellEnvironment cell, int month, bool northern)
		=> _temperature(cell.Temperature, cell.Seasons, SeasonalCycle.Validate(month), northern);
	public RainfallLevel RainfallAt(CellEnvironment cell, int month, bool northern)
		=> _rain(cell.Rainfall, cell.WetSeason, SeasonalCycle.Validate(month), northern);
	public SoilFertility Soil(CellEnvironment cell) => _soil(cell.Terrain, cell.Rainfall, cell.Koppen);
	public WaterSupply FreshWater(CellEnvironment cell, WaterAccess access) => _supply(cell.Terrain, cell.Rainfall, access);
}
