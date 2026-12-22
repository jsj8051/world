using System;
using System.Text.Json.Serialization;
using World.Data.Configuration;

namespace World.Data.Generation;

public enum SeaLevelPreset { Low, Standard, High }
public enum TerrainReliefPreset { Gentle, Standard, Rugged }
public enum TemperaturePreset { Cold, Standard, Hot }
public enum SeasonalityPreset { Weak, Standard, Strong }
public enum RainfallPreset { Dry, Standard, Wet }

/// <summary>用户界面可编辑的地图生成设置，不复制全部底层模拟参数。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GenerationConfig : ProfileSettings
{
	[JsonRequired] public int Seed { get; set; } = 42;
	[JsonRequired] public ContinentLayout Layout { get; set; } = ContinentLayout.Auto;
	[JsonRequired] public SeaLevelPreset SeaLevel { get; set; } = SeaLevelPreset.Standard;
	[JsonRequired] public int PlateCount { get; set; } = 8;
	[JsonRequired] public TerrainReliefPreset Relief { get; set; } = TerrainReliefPreset.Standard;
	[JsonRequired] public TemperaturePreset Temperature { get; set; } = TemperaturePreset.Standard;
	[JsonRequired] public SeasonalityPreset Seasonality { get; set; } = SeasonalityPreset.Standard;
	[JsonRequired] public RainfallPreset Rainfall { get; set; } = RainfallPreset.Standard;

	public const int MinimumPlateCount = 4;
	public const int MaximumPlateCount = 24;

	/// <summary>校验用户配置的结构约束；不执行底层参数映射或生成逻辑。</summary>
	public override void Validate()
	{
		RequireDefined(Layout, nameof(Layout));
		RequireDefined(SeaLevel, nameof(SeaLevel));
		RequireDefined(Relief, nameof(Relief));
		RequireDefined(Temperature, nameof(Temperature));
		RequireDefined(Seasonality, nameof(Seasonality));
		RequireDefined(Rainfall, nameof(Rainfall));
		if (PlateCount < MinimumPlateCount || PlateCount > MaximumPlateCount)
			throw new ArgumentOutOfRangeException(nameof(PlateCount), PlateCount,
				$"板块数量必须在 {MinimumPlateCount} 到 {MaximumPlateCount} 之间。");
	}

	static void RequireDefined<TEnum>(TEnum value, string name) where TEnum : struct, Enum
	{
		if (!Enum.IsDefined(value))
			throw new ArgumentOutOfRangeException(name, value, $"{name} 不是支持的选项。");
	}
}
