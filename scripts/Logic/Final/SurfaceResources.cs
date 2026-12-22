using System;
using World.Data;

namespace World.Logic;

/// <summary>按已发布的地貌、气候和分类评价资源。取水条件由淡水可达性计算提供。</summary>
internal static class SurfaceResources
{
	internal static SoilFertility Soil(Landform terrain, RainfallLevel rainfall, BiomeType? koppen) => koppen switch
	{
		null or BiomeType.IceCap or BiomeType.HotDesert or BiomeType.ColdDesertKoppen => SoilFertility.Barren,
		BiomeType.Tundra or BiomeType.Subarctic or BiomeType.TropicalRainforest => SoilFertility.Poor,
		_ when terrain is Landform.Mountains or Landform.MountainRange => SoilFertility.Poor,
		_ when rainfall <= RainfallLevel.Limited => SoilFertility.Average,
		_ when terrain is Landform.Plain or Landform.Basin => SoilFertility.Rich,
		_ => SoilFertility.Fertile,
	};

	// 雨养评价只使用降水等级和地表可用性，不依赖额外水源。
	internal static SoilFertility RainFedSoil(Landform terrain, RainfallLevel rainfall, BiomeType? koppen) =>
		koppen == null || koppen == BiomeType.IceCap ? SoilFertility.Barren
			: (SoilFertility)Math.Clamp((int)rainfall - 1, 0, (int)SoilFertility.Rich);

	internal static WaterSupply FreshWater(Landform terrain, RainfallLevel rainfall, WaterAccess access)
	{
		if (terrain == Landform.Ocean) return WaterSupply.Sparse;
		if (terrain == Landform.Lake) return WaterSupply.Abundant;
		int water = Math.Clamp((int)rainfall - 1, 0, 4);
		int minimum = access switch { WaterAccess.Perennial => 3, WaterAccess.Seasonal => 1, _ => 0 };
		return (WaterSupply)Math.Max(minimum, water);
	}
}
