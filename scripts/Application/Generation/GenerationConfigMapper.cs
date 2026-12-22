using System;
using World.Data;
using World.Data.Generation;

namespace World.Application.Generation;

/// <summary>从稳定默认参数创建独立世界定义：不读参数档、不写盘。</summary>
public static class GenerationConfigMapper
{
	public static WorldSpec CreateWorldSpec(GenerationConfig config, WorldSpec defaults)
	{
		ArgumentNullException.ThrowIfNull(config);
		ArgumentNullException.ThrowIfNull(defaults);
		config.Validate();
		if (defaults.Plate == null || defaults.Terrain == null || defaults.Climate == null || defaults.OceanFloor == null)
			throw new ArgumentException("默认世界参数必须包含全部配置段。", nameof(defaults));
		var result = defaults.Copy();
		result.Seed = config.Seed;
		result.Layout = config.Layout;
		result.Plate.PlateCount = config.PlateCount;
		result.Terrain.SeaLevelM = config.SeaLevel switch
		{
			SeaLevelPreset.Low => -100f, SeaLevelPreset.Standard => 0f, SeaLevelPreset.High => 100f,
			_ => throw new ArgumentOutOfRangeException(nameof(config))
		};
		result.Terrain.VerticalScale = config.Relief switch
		{
			TerrainReliefPreset.Gentle => 14f, TerrainReliefPreset.Standard => 20f, TerrainReliefPreset.Rugged => 26f,
			_ => throw new ArgumentOutOfRangeException(nameof(config))
		};
		result.Climate.TemperatureOffset = config.Temperature switch
		{
			TemperaturePreset.Cold => -1f, TemperaturePreset.Standard => 0, TemperaturePreset.Hot => 1f,
			_ => throw new ArgumentOutOfRangeException(nameof(config))
		};
		result.Climate.SeasonalContrast = config.Seasonality switch
		{
			SeasonalityPreset.Weak => 0.5f, SeasonalityPreset.Standard => 1f, SeasonalityPreset.Strong => 1.5f,
			_ => throw new ArgumentOutOfRangeException(nameof(config))
		};
		result.Climate.RainfallOffset = config.Rainfall switch
		{
			RainfallPreset.Dry => -1, RainfallPreset.Standard => 0, RainfallPreset.Wet => 1,
			_ => throw new ArgumentOutOfRangeException(nameof(config))
		};
		return result;
	}
}
