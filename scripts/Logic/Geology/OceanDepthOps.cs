using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>以海盆基准高程叠加深海丘陵，沿大陆边缘接入陆架和陆坡。</summary>
internal static class OceanDepthOps
{
	const float SeaLargeWavelengthKm = 7658f;
	const int SeaLargeOctaves = 5;
	const float SeaFineWavelengthKm = 1712f;
	const int SeaFineOctaves = 4;

	internal static float[] Build(Ball ball, int seed, TerrainSpec spec, bool[] continental,
		float abyssDepthM, ContinentalMargin margin)
	{
		var seaLarge = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Ocean_Sea), SeaLargeWavelengthKm, SeaLargeOctaves);
		var seaFine = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Ocean_SeaFine), SeaFineWavelengthKm, SeaFineOctaves);
		float width = spec.ShelfMinWidthKm + .38f * (spec.ShelfMaxWidthKm - spec.ShelfMinWidthKm);
		var depth = new float[ball.CellDirs.Length];
		BackgroundParallelism.ForEachIndex(depth.Length, i =>
		{
			if (continental[i])
			{
				// 平滑跨越壳型边界，陆侧需要使用共同的接缝高程。
				depth[i] = margin?.JoinHeightM ?? 0f;
				return;
			}
			var dir = ball.CellDirs[i];
			float deep = abyssDepthM + (spec.AbyssHillLargeM * seaLarge.Sample(dir)
				+ spec.AbyssHillFineM * seaFine.Sample(dir));
			if (margin != null) deep = MathF.Max(deep, margin.ShelfHeight(i, width, spec, deep));
			depth[i] = MathF.Min(spec.OceanShallowestM, deep);
		});

		FieldBlurOps.Blur(ball, depth, FieldBlurOps.NeighborMeanWeight, spec.OceanSmoothPasses);
		for (int i = 0; i < depth.Length; i++)
			if (!continental[i])
				depth[i] = Math.Clamp(depth[i], spec.OceanDeepestM, spec.OceanShallowestM);
		return depth;
	}
}
