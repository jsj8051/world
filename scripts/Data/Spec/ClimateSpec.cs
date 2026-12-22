namespace World.Data;

/// <summary>气候分区参数。冷暖偏移、降水偏移以等级为单位，季节和季风以默认强度为 1。</summary>
public sealed class ClimateSpec
{
	public float ObliquityDeg { get; set; } = 23.44f;
	public float RotationSpeed { get; set; } = 1;
	public bool Prograde { get; set; } = true;
	public float TemperatureOffset { get; set; }
	public float RainfallOffset { get; set; }
	public float SeasonalContrast { get; set; } = 1;
	public float MonsoonStrength { get; set; } = 1;
	public float RegionalScaleKm { get; set; } = 2600;
	public float RainShadowStrength { get; set; } = 0.5f;

	internal ClimateSpec Copy() => (ClimateSpec)MemberwiseClone();
}
