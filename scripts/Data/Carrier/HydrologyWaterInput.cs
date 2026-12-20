namespace World.Data;

/// <summary>水文投影需要的本轮地表径流与实际洼地蓄水，不包含天空和海洋库存。</summary>
internal sealed record HydrologyWaterInput(float[] RunoffMm, double[] StandingWaterKm3, float[][] MonthlyDischargeM3s);
