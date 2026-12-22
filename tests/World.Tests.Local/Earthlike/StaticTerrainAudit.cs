using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>固定生产分辨率，逐格核对原始海岸并量化地貌。可导出首个种子的两份高程。</summary>
internal static class StaticTerrainAudit
{
	internal static void Run(int firstSeed, int count, string exportPath)
	{
		var timer = Stopwatch.StartNew();
		var ball = new Ball(4, PlanetGeometry.ProductionRadius);
		Console.Error.WriteLine($"H3 res4 grid {timer.Elapsed.TotalSeconds:F3} s");
		Console.WriteLine("seed,seconds,landPct,lowPct,highPct,reliefM,peakM,pitsPct,largestLowKm2,largestHighKm2,largestPlateauKm2");
		foreach (int seed in Enumerable.Range(firstSeed, count))
		{
			var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = seed };
			timer.Restart();
			var (plate, terrain) = StaticTerrainGenerator.Generate(ball, spec);
			timer.Stop();
			float[] initial = BaseSurface.Build(ball, spec.Seed, spec.Terrain, spec.OceanFloor,
				plate.Facts.Crust, plate.Layout).HeightM;
			var height = terrain.Geometry.HeightM;
			for (int i = 0; i < height.Length; i++)
				if (!float.IsFinite(height[i]) || (initial[i] > 0) != (height[i] > 0)
					|| (initial[i] <= 0 && initial[i] != height[i]))
					throw new InvalidDataException($"种子 {seed} 格 {i} 高程无效或海陆、海底发生变化");
			Console.WriteLine(FormattableString.Invariant($"{seed},{timer.Elapsed.TotalSeconds:F3},{Measure(ball, height.ToArray())}"));
			if (seed == firstSeed && exportPath != null)
			{
				using var output = new StreamWriter(exportPath);
				output.WriteLine("h3,latDeg,lngDeg,initialM,staticM");
				for (int i = 0; i < height.Length; i++)
					output.WriteLine(FormattableString.Invariant(
						$"{ball.CellIds[i]:x},{ball.Geo.LatDeg[i]},{ball.Geo.LngDeg[i]},{initial[i]},{height[i]}"));
			}
		}
	}

	static string Measure(Ball ball, float[] height)
	{
		double[] area = ball.ExactCellAreasKm2.ToArray();
		var relief = new List<(double, double)>();
		var plateau = new bool[height.Length];
		double land = 0, high = 0, low = 0, pits = 0;
		for (int i = 0; i < height.Length; i++)
		{
			float h = height[i];
			if (h <= 0) continue;
			land += area[i];
			if (h >= 900) high += area[i];
			if (h <= 200) low += area[i];
			float min = h, max = h;
			bool pit = true;
			foreach (int j in ball.CellNeighbors[i])
			{
				min = Math.Min(min, height[j]);
				max = Math.Max(max, height[j]);
				pit &= height[j] > h;
			}
			if (pit) pits += area[i];
			if (min > 0) relief.Add((max - min, area[i]));
			plateau[i] = h >= 900 && max - min <= 300;
		}

		double Largest(Func<int, bool> matches)
		{
			var (id, count) = GridConnectivity.Components(ball, matches);
			if (count == 0) return 0;
			var sum = new double[count];
			for (int i = 0; i < id.Length; i++)
				if (id[i] >= 0) sum[id[i]] += area[i];
			return sum.Max();
		}

		double lowArea = Largest(i => height[i] is > 0 and <= 200);
		double highArea = Largest(i => height[i] >= 1800);
		double plateauArea = Largest(i => plateau[i]);
		double median = WeightedQuantile.InPlace(relief, 0.5) ?? throw new InvalidDataException("缺少内陆样本");
		return FormattableString.Invariant(
			$"{100 * land / area.Sum():F2},{100 * low / land:F2},{100 * high / land:F2},{median:F1},{height.Max():F0},{100 * pits / land:F2},{lowArea:F0},{highArea:F0},{plateauArea:F0}");
	}
}
