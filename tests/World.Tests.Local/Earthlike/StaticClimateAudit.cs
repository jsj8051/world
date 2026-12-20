using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class StaticClimateAudit
{
	internal static void Run(int[] seeds, string directory)
	{
		var clock = Stopwatch.StartNew();
		var ball = new Ball(4, PlanetGeometry.ProductionRadius);
		var styles = new[] { StaticClimateStyle.Standard, StaticClimateStyle.TerrainDriven };
		Console.Error.WriteLine($"H3 res4 grid {clock.Elapsed.TotalSeconds:F3} s");
		Console.WriteLine("seed,climate,seconds,rainMm,rainLatitudePct,densityLatitudePct,eqColdC,desertPct,steppePct,forestPct,savannaPct,suitablePct,riverCells,lakes,lowRims,pairs,windwardMm,leewardMm,windwardWetterPct");
		for (int index = 0; index < seeds.Length; index++)
		{
			int seed = seeds[index];
			var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = seed };
			float[] reference = null;
			if (index > 0) Array.Reverse(styles);
			foreach (var style in styles)
			{
				clock.Restart();
				var facts = StaticWorldGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional, climateStyle: style).Facts;
				clock.Stop();
				reference ??= facts.HeightM;
				Program.True(reference.SequenceEqual(facts.HeightM), "气候不得改变地表");
				StaticWaterTests.CheckWater(facts);
				var density = LandscapeMetrics.Density(facts);
				int lowRims = StaticWaterAudit.CountLowRims(facts);
				Console.WriteLine(FormattableString.Invariant(
					$"{seed},{style},{clock.Elapsed.TotalSeconds:F3},{Measure(facts, density)},{facts.RiverTopology.RiverCellCount},{facts.Lakes.LakeCount},{lowRims},{CompareSlopes(facts)}"));
				Program.True(lowRims == 0, $"种子 {seed} 湖泊越过盆缘");
				if (index != 0 || directory == null) continue;
				Directory.CreateDirectory(directory);
				ExportFields(facts, density, Path.Combine(directory, $"{style}-{seed}.csv"));
				if (style == StaticClimateStyle.TerrainDriven)
					StaticWaterAudit.SaveAndVerify(facts, Path.Combine(directory, $"earthlike-{seed}.wmap"), $"地形气候 · {seed}");
			}
		}
	}

	// 面积加权的纬带间方差占总方差的比例，分别报告年雨量和承载密度。
	sealed class LatitudeVariation
	{
		readonly double[] _areas = new double[36], _sums = new double[36];
		double _squares;
		internal void Add(float latitude, double area, float value)
		{
			int band = Math.Clamp((int)((90 + latitude) / 5), 0, 35);
			_areas[band] += area;
			_sums[band] += area * value;
			_squares += area * value * value;
		}

		internal double ExplainedPercent()
		{
			double center = Math.Pow(_sums.Sum(), 2) / _areas.Sum();
			double between = 0;
			for (int b = 0; b < _areas.Length; b++)
				if (_areas[b] > 0) between += _sums[b] * _sums[b] / _areas[b];
			return _squares <= center ? 0 : 100 * (between - center) / (_squares - center);
		}
	}

	static string Measure(WorldFacts facts, float[] density)
	{
		var precipitation = new LatitudeVariation();
		var capacity = new LatitudeVariation();
		double dry = 0, steppe = 0, forest = 0, savanna = 0, suitable = 0, total = 0, rain = 0, equator = 0, cold = 0;
		var ball = facts.Ball;
		for (int i = 0; i < density.Length; i++)
		{
			Program.True(float.IsFinite(facts.PrecipitationMm[i]) && facts.PrecipitationMm[i] >= 0 &&
				float.IsFinite(facts.TemperatureC[i]) && float.IsFinite(density[i]) && density[i] >= 0,
				"降水、气温和人口承载密度必须有效");
			if (facts.BiomeByCell[i] is not BiomeType biome) continue;
			double area = ball.ExactCellAreasKm2[i];
			float latitude = ball.Geo.LatDeg[i];
			total += area;
			rain += area * facts.PrecipitationMm[i];
			precipitation.Add(latitude, area, facts.PrecipitationMm[i]);
			capacity.Add(latitude, area, density[i]);
			if (Math.Abs(latitude) < 10 && facts.HeightM[i] - facts.SeaLevelM < 900)
			{
				equator += area;
				cold += area * facts.ColdMonthC[i];
			}
			if (density[i] >= 0.5f) suitable += area;
			switch (biome)
			{
				case BiomeType.HotDesert or BiomeType.ColdDesertKoppen: dry += area; break;
				case BiomeType.HotSteppe or BiomeType.ColdSteppe: steppe += area; break;
				case BiomeType.TropicalRainforest or BiomeType.TropicalMonsoon: forest += area; break;
				case BiomeType.TropicalSavanna: savanna += area; break;
			}
		}
		return FormattableString.Invariant(
			$"{rain / total:F1},{precipitation.ExplainedPercent():F2},{capacity.ExplainedPercent():F2},{cold / equator:F2},{100 * dry / total:F2},{100 * steppe / total:F2},{100 * forest / total:F2},{100 * savanna / total:F2},{100 * suitable / total:F2}");
	}

	static string CompareSlopes(WorldFacts facts)
	{
		var ball = facts.Ball;
		double up = 0, down = 0;
		int samples = 0, wetter = 0;
		float offset = MathF.Tan(140f / SphericalFbmNoise.WorldRadiusKm);
		for (int i = 0; i < facts.HeightM.Length; i++)
		{
			if (facts.HeightM[i] - facts.SeaLevelM < 1000) continue;
			for (int m = 0; m < 12; m++)
			{
				var wind = facts.Wind.Low.Monthly[m][i];
				if (wind.Length() < 0.2f) continue;
				var step = wind.Normalized() * offset;
				int a = BallGeoIndex.CellAt(ball, (ball.CellDirs[i] - step).Normalized());
				int b = BallGeoIndex.CellAt(ball, (ball.CellDirs[i] + step).Normalized());
				if (facts.BiomeByCell[a] == null || facts.BiomeByCell[b] == null ||
					Math.Abs(facts.HeightM[a] - facts.HeightM[b]) > 300 ||
					facts.HeightM[i] - Math.Max(facts.HeightM[a], facts.HeightM[b]) < 250) continue;
				var rain = facts.PrecipitationMonthlyMm[m];
				up += rain[a];
				down += rain[b];
				if (rain[a] > rain[b]) wetter++;
				samples++;
			}
		}
		return FormattableString.Invariant($"{samples},{up / samples:F2},{down / samples:F2},{100.0 * wetter / samples:F2}");
	}

	static void ExportFields(WorldFacts facts, float[] density, string path)
	{
		using var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
		writer.WriteLine("h3,latDeg,lngDeg,heightM,rainMm,coldC,biome,peoplePerKm2");
		var ball = facts.Ball;
		for (int i = 0; i < density.Length; i++)
			writer.WriteLine(FormattableString.Invariant(
				$"{ball.CellIds[i]:x},{ball.Geo.LatDeg[i]},{ball.Geo.LngDeg[i]},{facts.HeightM[i]},{facts.PrecipitationMm[i]},{facts.ColdMonthC[i]},{facts.BiomeByCell[i]},{density[i]}"));
	}
}
