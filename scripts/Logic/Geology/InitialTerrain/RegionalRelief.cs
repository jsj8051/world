using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>在区域坡面上保留局部起伏，让相邻山峰间的山口共享山系底座。垂向参数均为基准米。</summary>
internal static class RegionalRelief
{
	const float RegionalRadiusKm = 110;

	internal static float[] Shape(Ball ball, float[] height, HighlandOps.Field highlands, int seed, TerrainSpec terrain)
	{
		float sea = terrain.SeaLevelM;
		float scale = ElevationScale.From(terrain);
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		var ridges = new RidgeRelief(seed, terrain, spacing);
		var elevation = Array.ConvertAll(height, h => Math.Max(0, (h - sea) / scale));
		var regional = Array.ConvertAll(elevation, h => Math.Min(h, 90));
		// 限制山峰对周围平原的抬升。陆缘以零高度为基准，避免深海把陆地拉到海面以下。
		int passes = Math.Clamp((int)Math.Round(2 * Math.Pow(RegionalRadiusKm / spacing, 2)), 1, 24);
		FieldBlurOps.Blur(ball, regional, FieldBlurOps.NeighborMeanWeight, passes);
		var belt = Array.ConvertAll(highlands.MountainM, m => Math.Min(180, m));
		FieldBlurOps.Blur(ball, belt, FieldBlurOps.NeighborMeanWeight, passes);
		var result = (float[])height.Clone();
		for (int i = 0; i < height.Length; i++)
		{
			float h = elevation[i];
			if (h <= 0) continue;
			float rugged = MathOps.Smoothstep(34, 85, regional[i]);
			// 在偏离区域坡面较多的局部洼地或凸起处加强过渡，平缓坡面保留细节。
			float anomaly = MathOps.Smoothstep(3, 14, Math.Abs(regional[i] - h));
			float weight = (0.19f + 0.29f * anomaly) * (1 - rugged) * (1 - MathOps.Smoothstep(48, 90, h));
			float slope = h + (regional[i] - h) * weight;
			// 限制孤峰对周围的影响。宽山带中的山口共享部分抬升，谷地和峰顶保留高差。
			float support = MathOps.Smoothstep(24, 92, belt[i]) * MathOps.Smoothstep(10, 45, h);
			slope += support * Math.Max(0, 36 - 0.18f * h);
			slope += ridges.OffsetM(ball.CellDirs[i], belt[i], h);
			slope += PlateauRelief.OffsetM(ball, i, elevation, highlands);
			result[i] = Math.Max(MathF.BitIncrement(sea), sea + slope * scale);
		}
		return result;
	}
}
