namespace World.Data;

/// <summary>同一轮的水循环输出。下游只消费所需的径流和蓄水字段。</summary>
internal sealed record WaterCycleResult(PlanetWaterState State, float[][] PrecipitationMm,
	float[] EvaporationMm, float[] RunoffMm,
	float[][] MonthlyDischargeM3s, double EvaporatedKm3, double PrecipitatedKm3);
