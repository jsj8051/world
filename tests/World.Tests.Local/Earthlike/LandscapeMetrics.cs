using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>同分辨率比较陆海边缘、高山连通性、入海流域和文明可用地。</summary>
internal static class LandscapeMetrics
{
	internal const string Columns = "landPct,mainOceanPct,coastKm,islets,highPct,reliefM,rangeKm,rangeAreaKm2,seaBasinKm2,seaDrainPct,riverKm,suitablePct,suitableRegionKm2";

	internal static void CheckShelf(WorldFacts facts, float[] initial)
	{
		for (int i = 0; i < initial.Length; i++)
		{
			if (initial[i] > facts.SeaLevelM) continue;
			Program.True(facts.HeightM[i] >= initial[i], "改造海岸不能挖深既有海床");
			if (initial[i] <= facts.SeaLevelM - 500)
				Program.True(facts.HeightM[i] == initial[i], "深海高程改变");
		}
	}

	internal static float[] Density(WorldFacts facts)
	{
		var capacity = SettlementCapacityField.Build(facts.Ball, facts.FinalLand, facts.BiomeByCell,
			facts.TemperatureC, facts.PrecipitationMm, facts.FinalDistToCoast, facts.SpatialIndex.NearestRiverDistHops);
		double gridArea = SpatialScale.Of(facts.Ball).CellAreaKm2;
		return Array.ConvertAll(capacity, c => (float)(c / gridArea));
	}

	internal static string Measure(WorldFacts facts, float[] density)
	{
		var ball = facts.Ball;
		var area = ball.ExactCellAreasKm2.ToArray();
		var regions = new TerrainRegions(ball, area);
		var land = facts.FinalLand;
		var height = facts.HeightM;
		var ranges = new bool[land.Length];
		var suitable = new bool[land.Length];
		var basins = new double[facts.Basins.BasinCount];
		var relief = new List<(double, double)>();
		double dry = 0, high = 0, coast = 0, fertile = 0;
		for (int i = 0; i < land.Length; i++)
		{
			Program.True(float.IsFinite(height[i]) && float.IsFinite(density[i]) && density[i] >= 0,
				"海拔和承载密度必须有效");
			if (!land[i]) continue;
			dry += area[i];
			if (height[i] - facts.SeaLevelM >= 900) high += area[i];
			ranges[i] = height[i] - facts.SeaLevelM >= 1800;
			suitable[i] = density[i] >= 0.5f;
			if (suitable[i]) fertile += area[i];
			if (facts.Basins.TerminatesAtOcean[i]) basins[facts.Basins.BasinId[i]] += area[i];
			float min = height[i], max = height[i];
			foreach (int j in ball.CellNeighbors[i])
			{
				min = Math.Min(min, height[j]);
				max = Math.Max(max, height[j]);
				if (!land[j]) coast += (area[i] + area[j]) / (3 * SpatialScale.DistanceKm(ball.CellDirs[i], ball.CellDirs[j]));
			}
			if (min > facts.SeaLevelM) relief.Add((max - min, area[i]));
		}

		double Area(int[] cells) => cells.Sum(i => area[i]);
		double Largest(bool[] mask) => regions.Components(mask).Select(Area).DefaultIfEmpty().Max();
		double ocean = Largest(Array.ConvertAll(land, v => !v));
		int islets = regions.Components(land).Count(c => c.Length == 1);
		double median = WeightedQuantile.InPlace(relief, 0.5) ?? 0;
		double rangeKm = regions.Components(ranges).Select(c => SpanEstimate(facts, c)).DefaultIfEmpty().Max();
		return FormattableString.Invariant(
			$"{dry * 100 / area.Sum():F2},{ocean * 100 / (area.Sum() - dry):F3},{coast:F0},{islets},{high * 100 / dry:F2},{median:F1},{rangeKm:F0},{Largest(ranges):F0},{basins.Max():F0},{basins.Sum() * 100 / dry:F2},{LongestRiverKm(facts):F0},{fertile * 100 / dry:F2},{Largest(suitable):F0}");
	}

	// 从任意格找最远端，再从该端找另一端。只当作跨度下界，避免大块高地的平方开销。
	static double SpanEstimate(WorldFacts facts, int[] cells)
	{
		var dirs = facts.Ball.CellDirs;
		double Distance(int a, int b) => SpatialScale.DistanceKm(dirs[a], dirs[b]);
		int tip = cells.MaxBy(i => Distance(cells[0], i));
		return cells.Max(i => Distance(tip, i));
	}

	static double LongestRiverKm(WorldFacts facts)
	{
		var dirs = facts.Ball.CellDirs;
		var length = new double[dirs.Length];
		var river = facts.Rivers;
		foreach (int cell in Enumerable.Range(0, dirs.Length)
			.Where(i => river.IsRiver[i] && facts.Basins.TerminatesAtOcean[i])
			.OrderBy(i => facts.HeightM[i]))
		{
			int next = river.Downstream[cell];
			length[cell] = length[next] + SpatialScale.DistanceKm(dirs[cell], dirs[next]);
		}
		return length.Max();
	}
}
