using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>沿部分浅水陆架抬升断续的离岸岛链。先筛完整岛体，再写回岸线高程。</summary>
internal static class ShelfIslands
{
	const float InnerKm = 140, OuterKm = 430;
	const float PeakWavelengthKm = 720;
	const double MinimumAreaKm2 = 10_000;

	internal static void Raise(Ball ball, int seed, float[] original, float[] coast, float[] distanceKm,
		float sea, float scale, bool archipelago)
	{
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		if (3 * spacing > OuterKm - InnerKm) return;
		var belt = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_IslandBelt), 2600, 1);
		var offset = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_IslandOffset), 1150, 1);
		var peaks = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_IslandPeaks),
			PeakWavelengthKm, NoiseSampling.ClampOctaves(2, PeakWavelengthKm, 3 * spacing));
		var uplift = new float[coast.Length];
		for (int i = 0; i < coast.Length; i++)
		{
			float distance = distanceKm[i];
			if (distance <= InnerKm || distance >= OuterKm || original[i] > sea || coast[i] > sea) continue;
			float depth = (sea - original[i]) / scale;
			if (depth >= 12 || TouchesLand(ball, i, coast, sea)) continue;

			var direction = ball.CellDirs[i];
			float arc = belt.Sample(direction);
			float strength = MathOps.Smoothstep(archipelago ? -.12f : .02f, .34f, arc);
			if (strength <= 0) continue;
			// 岛弧的离岸距离独立变化，避免长岛等距描出海岸的轮廓。
			float axisKm = 285 + 210 * offset.Sample(direction);
			float profile = 1 - MathOps.Smoothstep(0, 145, Math.Abs(distance - axisKm));
			float crest = .34f + 1.2f * peaks.Sample(direction);
			uplift[i] = 18 * strength * profile * crest - depth;
		}

		var (island, count) = GridConnectivity.Components(ball, i => uplift[i] > 0);
		var areas = new double[count];
		var cells = new int[count];
		var area = ball.ExactCellAreasKm2;
		for (int i = 0; i < island.Length; i++)
		{
			if (island[i] < 0) continue;
			areas[island[i]] += area[i];
			cells[island[i]]++;
		}
		for (int i = 0; i < island.Length; i++)
		{
			int id = island[i];
			if (id >= 0 && cells[id] >= 2 && areas[id] >= MinimumAreaKm2)
				coast[i] = sea + scale * uplift[i];
		}
	}

	static bool TouchesLand(Ball ball, int cell, float[] coast, float sea)
	{
		foreach (int neighbor in ball.CellNeighbors[cell])
			if (coast[neighbor] > sea) return true;
		return false;
	}
}
