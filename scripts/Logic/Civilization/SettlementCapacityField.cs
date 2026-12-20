using System;
using System.Collections.Generic;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>
/// 每格可承载的村庄人口：由格面积、群系密度、温度、降水和到海/河的跳数合成。
/// 纯数组输入，不读 <c>WorldFacts</c>，便于用小型夹具单测。
/// </summary>
public static class SettlementCapacityField
{
	const float ComfortTemperatureC = 14f;
	const float TemperatureSpanC = 30f;
	const float MinTemperatureFactor = 0.2f;
	const float RainReferenceMm = 1000f;
	const float MinRainFactor = 0.3f;
	const float MaxRainFactor = 1.2f;
	const float CoastWaterBonus = 0.35f;
	const float RiverWaterBonus = 0.35f;
	const int WaterReachHops = 1;

	/// <summary>逐格承载人口（人）；海格、冰原和无群系格为 0。</summary>
	public static float[] Build(Ball ball, bool[] land, IReadOnlyList<BiomeType?> biome, float[] temperatureC,
		float[] precipitationMm, int[] distToCoast, int[] distToRiver)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		int cellCount = ball.CellIds.Length;
		Aligned(land, cellCount, nameof(land));
		Aligned(biome, cellCount, nameof(biome));
		Aligned(temperatureC, cellCount, nameof(temperatureC));
		Aligned(precipitationMm, cellCount, nameof(precipitationMm));
		Aligned(distToCoast, cellCount, nameof(distToCoast));
		Aligned(distToRiver, cellCount, nameof(distToRiver));

		double cellAreaKm2 = SpatialScale.Of(ball).CellAreaKm2;
		var capacity = new float[cellCount];
		for (int cell = 0; cell < cellCount; cell++)
		{
			if (!land[cell] || biome[cell] is not BiomeType type) continue;
			float density = BaseDensityPeoplePerKm2(type);
			if (density <= 0f) continue;
			float temperatureFactor = Math.Clamp(
				1f - MathF.Abs(temperatureC[cell] - ComfortTemperatureC) / TemperatureSpanC,
				MinTemperatureFactor, 1f);
			float waterFactor = 1f;
			if (distToCoast[cell] >= 0 && distToCoast[cell] <= WaterReachHops) waterFactor += CoastWaterBonus;
			if (distToRiver[cell] >= 0 && distToRiver[cell] <= WaterReachHops) waterFactor += RiverWaterBonus;
			float rainFactor = Math.Clamp(precipitationMm[cell] / RainReferenceMm, MinRainFactor, MaxRainFactor);
			capacity[cell] = (float)(cellAreaKm2 * density * temperatureFactor * waterFactor * rainFactor);
		}
		return capacity;
	}

	/// <summary>群系基准人口密度（人/km²；0 = 不可居）。</summary>
	internal static float BaseDensityPeoplePerKm2(BiomeType type) => type switch
	{
		BiomeType.IceCap => 0f,
		BiomeType.Tundra => 0.02f,
		BiomeType.TropicalRainforest => 0.5f,
		BiomeType.TropicalMonsoon => 0.8f,
		BiomeType.TropicalSavanna => 1.0f,
		BiomeType.HotDesert => 0.02f,
		BiomeType.ColdDesertKoppen => 0.02f,
		BiomeType.HotSteppe => 0.3f,
		BiomeType.ColdSteppe => 0.3f,
		BiomeType.HumidSubtropical => 2.0f,
		BiomeType.Oceanic => 1.8f,
		BiomeType.MonsoonSubtropical => 2.0f,
		BiomeType.MediterraneanHot => 1.4f,
		BiomeType.MediterraneanCool => 1.4f,
		BiomeType.ContinentalHot => 1.6f,
		BiomeType.ContinentalWarm => 1.6f,
		BiomeType.ContinentalDry => 0.8f,
		BiomeType.Subarctic => 0.15f,
		_ => 0f,
	};

	static void Aligned<T>(T[] field, int cellCount, string name)
	{
		if (field == null) throw new ArgumentNullException(name);
		if (field.Length != cellCount)
			throw new ArgumentException($"字段 {name} 长度 {field.Length} ≠ 格数 {cellCount}。", name);
	}

	static void Aligned<T>(IReadOnlyList<T> field, int cellCount, string name)
	{
		if (field == null) throw new ArgumentNullException(name);
		if (field.Count != cellCount)
			throw new ArgumentException($"字段 {name} 长度 {field.Count} ≠ 格数 {cellCount}。", name);
	}
}
