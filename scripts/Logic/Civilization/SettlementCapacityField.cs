using System;
using System.Collections.Generic;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>村庄承载取决于柯本区、地貌、环境等级和可达水源。</summary>
public static class SettlementCapacityField
{
	public static float[] Build(Ball ball, IReadOnlyList<CellEnvironment> cells, IReadOnlyList<int> distToCoast, IReadOnlyList<WaterAccess> waterAccess,
		EnvironmentRules rules)
	{
		ArgumentNullException.ThrowIfNull(ball);
		int count = ball.CellIds.Length;
		Aligned(cells, count, nameof(cells));
		Aligned(distToCoast, count, nameof(distToCoast));
		Aligned(waterAccess, count, nameof(waterAccess));
		ReadOnlySpan<float> comfort = [0.2f, 0.42f, 0.72f, 1, 0.94f, 0.68f, 0.32f];
		ReadOnlySpan<float> water = [0.3f, 0.52f, 0.8f, 1, 1.12f];
		ReadOnlySpan<float> fertility = [0.45f, 0.72f, 0.91f, 1, 1.15f];
		var capacity = new float[count];
		var areas = ball.ExactCellAreasKm2;
		for (int i = 0; i < count; i++)
		{
			var cell = cells[i];
			if (cell.Koppen is not BiomeType type) continue;
			float riverBonus = waterAccess[i] switch { WaterAccess.Perennial => 0.35f, WaterAccess.Seasonal => 0.12f, _ => 0 };
			float access = 1 + riverBonus + (distToCoast[i] is >= 0 and <= 1 ? 0.35f : 0);
			float usable = cell.Terrain switch
			{
				Landform.MountainRange => 0.22f, Landform.Mountains => 0.45f,
				Landform.Hills => 0.82f, Landform.Plateau => 0.7f, _ => 1,
			};
			double density = BaseDensityPeoplePerKm2(type) * usable * access * comfort[(int)cell.Temperature]
				* water[(int)rules.FreshWater(cell, waterAccess[i])] * fertility[(int)rules.Soil(cell)];
			capacity[i] = (float)(areas[i] * density);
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

	static void Aligned<T>(IReadOnlyList<T> field, int cellCount, string name)
	{
		if (field == null) throw new ArgumentNullException(name);
		if (field.Count != cellCount)
			throw new ArgumentException($"字段 {name} 长度 {field.Count} ≠ 格数 {cellCount}。", name);
	}
}
