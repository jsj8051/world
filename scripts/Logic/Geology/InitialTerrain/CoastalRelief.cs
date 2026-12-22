using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>按原海岸的有符号距离偏移陆架上的水陆交界。高岸、深海及大陆腹地不参与。</summary>
internal static class CoastalRelief
{
	const float MarginKm = 440;
	const float WavelengthKm = 1240;
	const float ContinentalMarginKm = 680;
	const float PeninsulaWavelengthKm = 1950;
	const float LowCoastLimitM = 14;
	const float BayDepthM = 9;

	internal static float[] Shape(Ball ball, int seed, float[] height, float sea, float scale, ContinentLayout layout)
	{
		var result = (float[])height.Clone();
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		var bays = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Headlands),
			Math.Max(WavelengthKm, 3 * spacing), NoiseSampling.ClampOctaves(4, WavelengthKm, 3 * spacing), gain: 0.68f);
		bool islands = layout == ContinentLayout.Archipelago;
		var peninsulas = islands ? null : new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Peninsulas),
			Math.Max(PeninsulaWavelengthKm, 3 * spacing), NoiseSampling.ClampOctaves(2, PeninsulaWavelengthKm, 3 * spacing));
		float reach = islands ? MarginKm : ContinentalMarginKm;
		var distanceKm = DistanceFieldOps.BoundaryDistanceKm(ball, Array.ConvertAll(height, h => h > sea), reach);
		if (distanceKm == null) return result;
		for (int i = 0; i < height.Length; i++)
		{
			float distance = distanceKm[i];
			if (distance >= reach) continue;
			float z = (height[i] - sea) / scale;
			float target = height[i];
			if (distance < MarginKm && Math.Abs(z) < 22)
			{
				float weight = (1 - MathOps.Smoothstep(120, MarginKm, distance))
					* (1 - MathOps.Smoothstep(8, 22, Math.Abs(z)));
				float offset = 525 * bays.Sample(ball.CellDirs[i]);
				if (islands) offset += IslandCoastalPlainKm(distance, z);
				float profile = 0.055f * ((z > 0 ? distance : -distance) + offset);
				target += weight * (profile - z) * scale;
			}
			if (peninsulas != null && Math.Abs(z) < LowCoastLimitM)
				target += ContinentalOffsetM((target - sea) / scale, z, distance, peninsulas.Sample(ball.CellDirs[i])) * scale;
			// 海侧保留原陆架坡度，只向上过渡到岬角。新淹没处渐近浅海深度。
			if (z <= 0 && target <= height[i]) continue;
			if (z > 0 && target < sea)
			{
				float depth = BayDepthM * scale;
				target = sea - depth * MathF.Tanh((sea - target) / depth);
			}
			result[i] = target;
		}

		RemoveIsolatedFragments(ball, height, result, distanceKm, reach, sea, scale);
		ShelfIslands.Raise(ball, seed, height, result, distanceKm, sea, scale, islands);
		return result;
	}

	// 沿长波场的零线向低地切入狭湾。两湾之间只展宽浅滩，已有高岸不再叠高。垂向为基准米。
	static float ContinentalOffsetM(float shelfM, float originalM, float distanceKm, float noise)
	{
		float inlet = 1 - MathOps.Smoothstep(0.015f, 0.205f, Math.Abs(noise));
		float lowland = 1 - MathOps.Smoothstep(5, LowCoastLimitM, Math.Abs(originalM));
		float cut = inlet * (1 - MathOps.Smoothstep(135, ContinentalMarginKm, distanceKm));
		float extension = (1 - inlet) * (1 - MathOps.Smoothstep(0, 350, distanceKm));
		return lowland * (extension * Math.Clamp(3 - shelfM, 0, 10) - cut * 22);
	}

	// 只展宽岛屿附近的浅水缓坡，保留外海深槽和岛内山地。宽度按球面距离平滑过渡。
	static float IslandCoastalPlainKm(float distanceKm, float elevation)
		=> 130f * (1 - MathOps.Smoothstep(80, 260, distanceKm))
			* (1 - MathOps.Smoothstep(2, 10, Math.Abs(elevation)));

	// 去掉偏移后新生的单格残片，原本独立的小岛仍由岸坡高度决定。
	static void RemoveIsolatedFragments(Ball ball, float[] height, float[] result, float[] distanceKm, float reach, float sea, float scale)
	{
		for (int i = 0; i < height.Length; i++)
		{
			if (result[i] <= sea || distanceKm[i] >= reach) continue;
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
