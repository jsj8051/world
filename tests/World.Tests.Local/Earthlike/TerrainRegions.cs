using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Tests;

internal sealed class TerrainRegions(Ball ball, double[] area)
{
	internal IEnumerable<int[]> Components(bool[] mask)
	{
		var seen = new bool[mask.Length];
		for (int seed = 0; seed < mask.Length; seed++)
		{
			if (!mask[seed] || seen[seed]) continue;
			var cells = new List<int> { seed };
			seen[seed] = true;
			for (int i = 0; i < cells.Count; i++)
			foreach (int next in ball.CellNeighbors[cells[i]])
			{
				if (!mask[next] || seen[next]) continue;
				seen[next] = true;
				cells.Add(next);
			}
			yield return cells.ToArray();
		}
	}

	internal double SpanKm(int[] cells)
	{
		double span = 0;
		for (int i = 0; i < cells.Length; i++)
		for (int j = 0; j < i; j++)
			span = Math.Max(span, SpatialScale.DistanceKm(ball.CellIds[cells[i]], ball.CellIds[cells[j]]));
		return span;
	}

	internal object Measure(SculptingSurfaceState surface)
	{
		double Height(int i) => surface.HeightM[i] - surface.SeaLevelM;
		var land = surface.HeightM.Select(h => h > surface.SeaLevelM).ToArray();
		var continents = Components(land).Select(c => c.Sum(i => area[i])).OrderDescending().ToArray();
		var oceans = Components(Array.ConvertAll(land, l => !l)).Select(c => c.Sum(i => area[i])).OrderDescending().ToArray();
		double dry = continents.Sum(), wet = oceans.Sum();
		double shallow = 0, deep = 0, coast = 0, steep = 0, lowland = 0, highland = 0, coastLength = 0;
		var relief = new List<(double, double)>();
		var slopes = new List<(double, double)>();
		var depth = new List<(double, double)>();
		var altitude = new List<(double, double)>();
		var distance = new double[land.Length];
		Array.Fill(distance, double.PositiveInfinity);
		var frontier = new PriorityQueue<int, double>();
		for (int i = 0; i < land.Length; i++)
		{
			double h = Height(i), min = h, max = h, slope = 0;
			foreach (int j in ball.CellNeighbors[i])
			{
				min = Math.Min(min, Height(j));
				max = Math.Max(max, Height(j));
				if (land[i] == land[j]) continue;
				double km = SpatialScale.DistanceKm(ball.CellDirs[i], ball.CellDirs[j]);
				distance[i] = Math.Min(distance[i], .5 * km);
				slope = Math.Max(slope, Math.Abs(h - Height(j)) / km);
				if (land[i]) coastLength += (area[i] + area[j]) / (3 * km);
			}
			if (land[i])
			{
				altitude.Add((h, area[i]));
				if (h <= 200) lowland += area[i];
				if (h >= 900) highland += area[i];
				if (min > 0) relief.Add((max - min, area[i]));
				else frontier.Enqueue(i, distance[i]);
			}
			else
			{
				depth.Add((-h, area[i]));
				if (h >= -200) shallow += area[i];
				if (h <= -3000) deep += area[i];
				if (max <= 0) continue;
				slopes.Add((slope, area[i]));
				coast += area[i];
				if (h <= -1000) steep += area[i];
			}
		}
		while (frontier.TryDequeue(out int i, out double km))
		{
			if (km != distance[i] || km >= 1000) continue;
			foreach (int j in ball.CellNeighbors[i])
			{
				if (!land[j]) continue;
				double next = km + SpatialScale.DistanceKm(ball.CellDirs[i], ball.CellDirs[j]);
				if (next >= distance[j]) continue;
				distance[j] = next;
				frontier.Enqueue(j, next);
			}
		}
		double inland = area.Where((_, i) => land[i] && distance[i] >= 1000).Sum();
		return new
		{
			LandFraction = dry / (wet + dry), LargestLandmassesKm2 = continents.Take(10),
			MajorLandmasses = continents.Count(a => a >= 1e7), MainOceanFraction = oceans.FirstOrDefault() / Math.Max(1, wet),
			CoastLengthEstimateKm = coastLength, InlandFraction = inland / Math.Max(1, dry),
			LowlandFraction = lowland / Math.Max(1, dry), HighlandFraction = highland / Math.Max(1, dry),
			MedianHeightM = WeightedQuantile.InPlace(altitude, .5), MedianReliefM = WeightedQuantile.InPlace(relief, .5),
			CoastSlopeP90MPerKm = WeightedQuantile.InPlace(slopes, .9), DeepCoastFraction = steep / Math.Max(1, coast),
			MedianDepthM = WeightedQuantile.InPlace(depth, .5), ShallowFraction = shallow / Math.Max(1, wet),
			DeepFraction = deep / Math.Max(1, wet), ActivePlates = surface.PlateOfCell.Distinct().Count()
		};
	}

}
