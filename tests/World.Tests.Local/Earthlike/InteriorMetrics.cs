using System;
using System.IO;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>以最终陆地、降水等级和柯本分区为准，独立测量大陆内部的地形与干湿差异。</summary>
internal static class InteriorMetrics
{
	internal const string Columns = "largestPlainKm2,broadPlainKm2,hillBeltKm2,largestInlandDesertKm2,desertCoreKm2,valleyPairs,valleyRainDeltaGrade,wetValleyKm2";
	const byte Plain = 1, Hills = 2, Desert = 4, Valley = 8;

	internal static string Measure(WorldFacts facts, string path, int[] pixels)
	{
		var ball = facts.Ball;
		var height = facts.HeightM;
		var areas = ball.ExactCellAreasKm2;
		var plain = new bool[height.Length];
		var hills = new bool[height.Length];
		var desert = new bool[height.Length];
		var marks = new byte[height.Length];
		var coast = DistanceFieldOps.BoundaryDistanceKm(ball, facts.FinalLand, 750);
		for (int i = 0; i < height.Length; i++)
		{
			if (facts.EnvironmentByCell[i].Koppen is not BiomeType type || coast[i] < 100) continue;
			float low = height[i], high = low;
			foreach (int j in ball.CellNeighbors[i])
			{
				low = Math.Min(low, height[j]);
				high = Math.Max(high, height[j]);
			}
			float elevation = height[i] - facts.SeaLevelM;
			plain[i] = elevation < 500 && high - low <= 100;
			hills[i] = elevation is >= 250 and < 900 && high - low is >= 120 and < 320;
			desert[i] = coast[i] >= 600 && type is BiomeType.HotDesert or BiomeType.ColdDesertKoppen;
		}

		double largestPlain = 0, broadPlain = 0, largestDesert = 0, core = 0, belt = 0;
		var regions = new TerrainRegions(ball);
		foreach (int[] cells in regions.Components(plain))
		{
			double area = 0;
			foreach (int i in cells) area += areas[i];
			largestPlain = Math.Max(largestPlain, area);
			if (area < 100_000) continue;
			broadPlain += area;
			foreach (int i in cells) marks[i] |= Plain;
		}
		foreach (int[] cells in regions.Components(desert))
		{
			double area = 0;
			foreach (int i in cells)
			{
				area += areas[i];
				int neighbors = 0;
				foreach (int j in ball.CellNeighbors[i])
					if (desert[j]) neighbors++;
				if (neighbors < 4) continue;
				marks[i] |= Desert;
				core += areas[i];
			}
			largestDesert = Math.Max(largestDesert, area);
		}
		var toPlain = GridConnectivity.HopsFrom(ball, i => plain[i]);
		var toHighland = GridConnectivity.HopsFrom(ball, i => height[i] - facts.SeaLevelM >= 900);
		for (int i = 0; i < height.Length; i++)
			if (hills[i] && toPlain[i] is >= 1 and <= 3 && toHighland[i] is >= 1 and <= 3)
			{
				marks[i] |= Hills;
				belt += areas[i];
			}
		string valleys = ValleyRain(facts, marks, coast);
		File.WriteAllBytes(path, Array.ConvertAll(pixels, i => marks[i]));
		return FormattableString.Invariant($"{largestPlain:F0},{broadPlain:F0},{belt:F0},{largestDesert:F0},{core:F0},{valleys}");
	}

	static string ValleyRain(WorldFacts facts, byte[] marks, float[] coast)
	{
		var height = facts.HeightM;
		var rain = facts.EnvironmentByCell;
		var area = facts.Ball.ExactCellAreasKm2;
		int count = 0;
		double difference = 0, total = 0, wet = 0;
		for (int i = 0; i < height.Length; i++)
		{
			if (facts.EnvironmentByCell[i].Koppen == null || coast[i] < 100 || height[i] - facts.SeaLevelM >= 900
				|| facts.Rivers.DischargeM3s(i) < 1000) continue;
			double sum = 0, bank = 0;
			foreach (int j in facts.Ball.CellNeighbors[i])
			{
				if (facts.EnvironmentByCell[j].Koppen == null || facts.Rivers.DischargeM3s(j) >= 1000
					|| height[j] < height[i] || height[j] - height[i] > 120) continue;
				sum += area[j] * (int)rain[j].Rainfall;
				bank += area[j];
			}
			if (bank == 0) continue;
			count++;
			double delta = (int)rain[i].Rainfall - sum / bank;
			difference += area[i] * delta;
			total += area[i];
			if (delta < 0.5) continue;
			marks[i] |= Valley;
			wet += area[i];
		}
		return FormattableString.Invariant($"{count},{(total > 0 ? difference / total : 0):F2},{wet:F0}");
	}
}
