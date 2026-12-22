using System;
using System.IO;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>以地图环境等级测量海陆梯度、山脉雨影和热带森林边界。</summary>
internal static class ClimatePatternMetrics
{
	internal const string Columns = "slopePairs,windwardGrade,leewardGrade,windwardWetterPct,coastAreaKm2,inlandAreaKm2,coastRainGrade,inlandRainGrade,coastDesertPct,inlandDesertPct,steppePct,savannaPct,forestEdges,savannaEdgePct,dryEdgePct";

	internal static string Measure(WorldFacts facts) => CompareSlopes(facts, stride: 11)
		+ MeasureLowlandClimate(facts) + MeasureForestTransition(facts);

	internal static string CompareSlopes(WorldFacts facts, int stride)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(stride, 1);
		var ball = facts.Ball;
		double up = 0, down = 0;
		int samples = 0, wetter = 0;
		float offset = MathF.Tan(140f / PlanetGeometry.PhysicalRadiusKm);
		for (int i = 0; i < facts.HeightM.Length; i += stride)
		{
			if (facts.HeightM[i] - facts.SeaLevelM < 1000) continue;
			for (int m = 0; m < 12; m++)
			{
				var wind = facts.Wind.Low.VectorsAt(m + 1)[i];
				if (wind.Length() < 0.2f) continue;
				var step = wind.Normalized() * offset;
				int a = BallGeoIndex.CellAt(ball, (ball.CellDirs[i] - step).Normalized());
				int b = BallGeoIndex.CellAt(ball, (ball.CellDirs[i] + step).Normalized());
				if (facts.EnvironmentByCell[a].Koppen == null || facts.EnvironmentByCell[b].Koppen == null ||
					Math.Abs(facts.HeightM[a] - facts.HeightM[b]) > 300 ||
					facts.HeightM[i] - Math.Max(facts.HeightM[a], facts.HeightM[b]) < 250) continue;
				int first = (int)facts.Rules.RainfallAt(facts.EnvironmentByCell[a], m + 1, ball.CellDirs[a].Y >= 0);
				int second = (int)facts.Rules.RainfallAt(facts.EnvironmentByCell[b], m + 1, ball.CellDirs[b].Y >= 0);
				up += first;
				down += second;
				if (first > second) wetter++;
				samples++;
			}
		}
		return samples == 0 ? "0,0,0,0" : FormattableString.Invariant($"{samples},{up / samples:F2},{down / samples:F2},{100.0 * wetter / samples:F2}");
	}

	static double Ratio(double sum, double count) => count > 0 ? sum / count : 0;

	static string MeasureForestTransition(WorldFacts facts)
	{
		var area = facts.Ball.ExactCellAreasKm2;
		double steppe = 0, savanna = 0, land = 0;
		int edges = 0, toSavanna = 0, toDry = 0;
		for (int i = 0; i < area.Length; i++)
		{
			if (!facts.FinalLand[i]) continue;
			land += area[i];
			if (facts.EnvironmentByCell[i].Koppen is not BiomeType biome) continue;
			if (biome is BiomeType.HotSteppe or BiomeType.ColdSteppe) steppe += area[i];
			if (biome == BiomeType.TropicalSavanna) savanna += area[i];
			if (biome is not (BiomeType.TropicalRainforest or BiomeType.TropicalMonsoon)) continue;
			foreach (int j in facts.Ball.CellNeighbors[i])
			{
				if (facts.EnvironmentByCell[j].Koppen is not BiomeType neighbor ||
					neighbor is BiomeType.TropicalRainforest or BiomeType.TropicalMonsoon) continue;
				edges++;
				if (neighbor == BiomeType.TropicalSavanna) toSavanna++;
				if (neighbor is BiomeType.HotSteppe or BiomeType.ColdSteppe or BiomeType.HotDesert or BiomeType.ColdDesertKoppen) toDry++;
			}
		}
		return FormattableString.Invariant($",{100 * Ratio(steppe,land):F2},{100 * Ratio(savanna,land):F2},{edges},{100 * Ratio(toSavanna,edges):F2},{100 * Ratio(toDry,edges):F2}");
	}

	static string MeasureLowlandClimate(WorldFacts facts)
	{
		var distance = DistanceFieldOps.BoundaryDistanceKm(facts.Ball, facts.FinalLand, 1000);
		var area = facts.Ball.ExactCellAreasKm2;
		double near = 0, far = 0, wetNear = 0, wetFar = 0, dryNear = 0, dryFar = 0;
		for (int i = 0; i < area.Length; i++)
		{
			if (!facts.FinalLand[i] || facts.EnvironmentByCell[i].Koppen is not BiomeType biome) continue;
			if (Math.Abs(facts.Ball.Geo.LatDeg[i]) is < 15 or > 40 || facts.HeightM[i] - facts.SeaLevelM >= 900) continue;
			bool desert = biome is BiomeType.HotDesert or BiomeType.ColdDesertKoppen;
			if (distance[i] <= 250)
			{
				near += area[i];
				wetNear += area[i] * (int)facts.EnvironmentByCell[i].Rainfall;
				if (desert) dryNear += area[i];
			}
			else if (distance[i] >= 900)
			{
				far += area[i];
				wetFar += area[i] * (int)facts.EnvironmentByCell[i].Rainfall;
				if (desert) dryFar += area[i];
			}
		}
		return FormattableString.Invariant($",{near:F0},{far:F0},{Ratio(wetNear,near):F1},{Ratio(wetFar,far):F1},{100 * Ratio(dryNear,near):F2},{100 * Ratio(dryFar,far):F2}");
	}

	internal static void WriteMap(string path, WorldFacts facts, int[] pixels)
	{
		using var output = new BinaryWriter(File.Open(path, FileMode.CreateNew));
		foreach (int i in pixels)
		{
			output.Write(facts.EnvironmentByCell[i].Koppen is BiomeType biome ? (byte)biome : facts.FinalLand[i] ? (byte)1 : (byte)0);
			output.Write((byte)facts.EnvironmentByCell[i].Rainfall);
		}
	}
}
