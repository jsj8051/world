using System;
using Godot;
using World.Data;
using World.Logic;

namespace World.Render;

/// <summary>格心的色彩、相对水面高度、海岸符号和地形明暗。所有修饰都局限于绘制数据。</summary>
internal readonly record struct TerrainSample(Color Pigment, float Height, float Shore, float Shade, float Ruggedness,
	float SummerTemperature, float Moisture, float RiverInfluence, bool Lake)
{
	internal static TerrainSample Read(WorldFacts facts, int i)
	{
		var surface = facts.Surface[i];
		bool land = !surface.IsWater;
		bool lake = surface.Kind == SurfaceKind.Lake;
		var dir = facts.Ball.CellDirs[i];
		Vector3 east = Vector3.Up.Cross(dir).Normalized();
		Vector3 northwest = (dir.Cross(east) - east).Normalized();
		float shade = 0, roughness = 0;
		int sameSurface = 0;
		Color pigment = land ? LandPigment(facts.EnvironmentByCell[i]) * 2f : Colors.Black;
		foreach (int j in facts.Ball.CellNeighbors[i])
		{
			if (facts.Surface[j].Kind != surface.Kind) continue;
			if (land) pigment += LandPigment(facts.EnvironmentByCell[j]);
			float rise = facts.HeightM[j] - facts.HeightM[i];
			roughness += MathF.Abs(rise);
			shade -= rise * (facts.Ball.CellDirs[j] - dir).Normalized().Dot(northwest);
			sameSurface++;
		}
		int n = Math.Max(1, sameSurface);
		// 用同一侧的邻点估计坡向，避免海沟深度把海岸变成一圈黑边。
		float light = MathF.Tanh(shade / (n * (land ? 135f : 550f)));
		float relief = Math.Clamp(roughness / (n * 620f), 0, 1);
		// 同侧邻点少的海角和海湾收窄，格心始终保留原始的陆水符号。
		float shore = (land ? 1 : -1) * (0.27f + 0.15f * sameSurface);
		if (!land && !lake) shore -= Math.Min(5, Math.Max(0, facts.FinalDistToLand[i] - 1)) * 0.47f;
		if (land) pigment /= 2 + sameSurface;
		pigment.A = land ? 1f : 0f;
		float moisture = ClimateGrades.Normalize(facts.EnvironmentByCell[i].Rainfall);
		float river = 0f;
		if (land && facts.Rivers.IsRiver[i])
		{
			double flow = facts.Rivers.DischargeM3s(i);
			int grade = RiverDisplayHierarchy.Classify(flow);
			river = 0.25f * (grade + 1);
			if (facts.Rivers.IsSeasonal(i)) river *= 0.4f;
		}
		return new TerrainSample(pigment, surface.RelativeHeightM, shore, light, relief,
			SummerTint(facts.Rules, facts.EnvironmentByCell[i]), moisture, river, lake);
	}

	static Color LandPigment(CellEnvironment cell) => Vegetation(cell.Koppen.Value, ClimateGrades.Normalize(cell.Rainfall));

	// 与积雪着色器的融雪色带对齐。
	static float SummerTint(EnvironmentRules rules, CellEnvironment cell)
	{
		ReadOnlySpan<float> tint = [-12, 2, 8, 15, 20, 26, 32];
		return tint[(int)rules.TemperatureAt(cell, 7, true)];
	}

	internal static Color Vegetation(BiomeType biome, float moisture)
	{
		Color baseColor = biome switch
		{
			BiomeType.IceCap => new(0.90f, 0.94f, 0.95f),
			BiomeType.Tundra => new(0.58f, 0.61f, 0.49f),
			BiomeType.TropicalRainforest or BiomeType.TropicalMonsoon => new(0.15f, 0.36f, 0.22f),
			BiomeType.TropicalSavanna => new(0.57f, 0.64f, 0.32f),
			BiomeType.HotDesert => new(0.86f, 0.70f, 0.46f),
			BiomeType.ColdDesertKoppen => new(0.73f, 0.64f, 0.49f),
			BiomeType.HotSteppe or BiomeType.ColdSteppe => new(0.68f, 0.63f, 0.42f),
			BiomeType.MediterraneanHot or BiomeType.MediterraneanCool => new(0.59f, 0.61f, 0.37f),
			BiomeType.Subarctic => new(0.27f, 0.42f, 0.34f),
			BiomeType.Oceanic => new(0.37f, 0.55f, 0.36f),
			_ => new(0.30f, 0.47f, 0.29f)
		};
		if (biome == BiomeType.IceCap) return baseColor;
		float wetness = Math.Clamp(moisture, 0, 1);
		return baseColor.Lerp(new Color(0.10f, 0.31f, 0.21f), 0.4f * wetness);
	}
}
