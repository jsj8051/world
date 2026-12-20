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
		BiomeType? biome = facts.BiomeByCell[i];
		bool land = facts.FinalLand[i] && biome.HasValue;
		float height = facts.HeightM[i] - facts.SeaLevelM;
		bool lake = !land && facts.FinalLand[i];
		if (lake)
		{
			int depression = facts.Lakes.DepressionIdOf[i];
			int lakeIndex = facts.Lakes.LakeOfBasin[depression];
			height = facts.HeightM[i] - facts.Lakes.SurfaceElevationM[lakeIndex];
		}
		var dir = facts.Ball.CellDirs[i];
		Vector3 east = Vector3.Up.Cross(dir).Normalized();
		Vector3 northwest = (dir.Cross(east) - east).Normalized();
		float shade = 0, roughness = 0;
		int sameSurface = 0;
		Color pigment = land ? Vegetation(biome.Value, facts.PrecipitationMm[i]) * 2f : Colors.Black;
		foreach (int j in facts.Ball.CellNeighbors[i])
		{
			if (facts.BiomeByCell[j].HasValue != land || facts.FinalLand[j] != facts.FinalLand[i]) continue;
			if (land) pigment += Vegetation(facts.BiomeByCell[j].Value, facts.PrecipitationMm[j]);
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
		float moisture = Math.Clamp(facts.PrecipitationMm[i] / 1600f, 0f, 1f);
		float river = 0f;
		if (land && facts.Rivers.IsRiver[i])
		{
			double flow = facts.Rivers.DischargeM3s(i);
			int grade = RiverDisplayHierarchy.Classify(flow, facts.Rivers.FlowAccumKm2[i]);
			river = 0.25f * (grade + 1);
		}
		return new TerrainSample(pigment, height, shore, light, relief,
			facts.HotMonthC[i], moisture, river, lake);
	}

	static Color Vegetation(BiomeType biome, float precipitation)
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
		float wetness = Math.Clamp(precipitation / 1900f, 0, 1);
		return baseColor.Lerp(new Color(0.10f, 0.31f, 0.21f), 0.4f * wetness);
	}
}
