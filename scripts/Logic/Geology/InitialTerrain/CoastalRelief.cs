using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>按原海岸的有符号距离偏移陆架上的水陆交界。高岸、深海及大陆腹地不参与。</summary>
internal static class CoastalRelief
{
	const float MarginKm = 440;
	const float WavelengthKm = 1240;
	const float BayDepthM = 9;

	internal static float[] Shape(Ball ball, int seed, float[] height, float sea, float scale)
	{
		var result = (float[])height.Clone();
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		var bays = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Headlands),
			Math.Max(WavelengthKm, 3 * spacing), NoiseSampling.ClampOctaves(4, WavelengthKm, 3 * spacing), gain: 0.68f);
		var distanceKm = DistanceFieldOps.BoundaryDistanceKm(ball, Array.ConvertAll(height, h => h > sea), MarginKm);
		if (distanceKm == null) return result;
		for (int i = 0; i < height.Length; i++)
		{
			float distance = distanceKm[i];
			if (distance >= MarginKm) continue;
			float z = (height[i] - sea) / scale;
			float weight = (1 - MathOps.Smoothstep(120, MarginKm, distance))
				* (1 - MathOps.Smoothstep(8, 22, Math.Abs(z)));
			if (weight <= 0) continue;
			float offset = 525 * bays.Sample(ball.CellDirs[i]);
			float profile = 0.055f * ((z > 0 ? distance : -distance) + offset);
			// 海侧保留原陆架坡度，只向上过渡到岬角。新淹没处渐近浅海深度。
			if (z <= 0 && profile <= z) continue;
			float target = height[i] + weight * (profile - z) * scale;
			if (z > 0 && target < sea)
			{
				float depth = BayDepthM * scale;
				target = sea - depth * MathF.Tanh((sea - target) / depth);
			}
			result[i] = target;
		}

		RemoveIsolatedFragments(ball, height, result, distanceKm, sea, scale);
		return result;
	}

	// 去掉偏移后新生的单格残片，原本独立的小岛仍由岸坡高度决定。
	static void RemoveIsolatedFragments(Ball ball, float[] height, float[] result, float[] distanceKm, float sea, float scale)
	{
		for (int i = 0; i < height.Length; i++)
		{
			if (result[i] <= sea || distanceKm[i] >= MarginKm) continue;
			bool connected = false, wasConnected = false;
			foreach (int j in ball.CellNeighbors[i])
			{
				connected |= result[j] > sea;
				wasConnected |= height[j] > sea;
			}
			if (connected) continue;
			if (height[i] <= sea) result[i] = height[i];
			else if (wasConnected && height[i] - sea < 8 * scale) result[i] = sea - scale;
		}
	}
}
