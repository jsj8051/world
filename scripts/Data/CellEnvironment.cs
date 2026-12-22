using System;

namespace World.Data;

// 数值与地图环境列的编码一致。陆地海拔、冷暖、降水依次由低到高。
public enum Landform : byte { Ocean, Plain, Hills, Mountains, Plateau, Basin, MountainRange, Lake }
public enum ElevationLevel : byte { Ocean, Lowland, Low, Medium, High, VeryHigh }
public enum TemperatureLevel : byte { Frigid, Cold, Cool, Mild, Warm, Hot, Scorching }
public enum RainfallLevel : byte { Minimal, Scarce, Limited, Moderate, Abundant, Plentiful, Extreme }
public enum ThermalSeason : byte { Stable, Seasonal, Continental }
public enum RainSeason : byte { Even, SummerWet, Monsoon, WinterWet }
public enum WaterAccess : byte { None, Seasonal, Perennial }
public enum WaterSupply : byte { Sparse, Limited, Moderate, Rich, Abundant }
public enum SoilFertility : byte { Barren, Poor, Average, Fertile, Rich }

internal readonly record struct CirculationSettings(float Spin, float Tilt)
{
	internal static CirculationSettings From(ClimateSpec spec) =>
		new((spec.Prograde ? 1 : -1) * Math.Clamp(spec.RotationSpeed, 0, 2), Math.Clamp(spec.ObliquityDeg, -90, 90));
}

/// <summary>地块环境的七个保存值。水面没有柯本类型，月度和资源评价由所属世界提供。</summary>
public readonly record struct CellEnvironment(Landform Terrain, ElevationLevel Elevation,
	TemperatureLevel Temperature, RainfallLevel Rainfall, ThermalSeason Seasons, RainSeason WetSeason,
	BiomeType? Koppen);
