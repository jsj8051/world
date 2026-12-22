using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using World.Data;
using World.Application.Loading;
using World.Data.Maps;
using World.Data.Work;
using World.Logic;

namespace World.Tests;

internal static class WorldGenerationRegression
{
	static readonly JsonSerializerOptions Json = new()
	{
		WriteIndented = true,
		NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
		Converters = { new JsonStringEnumConverter() }
	};

	static readonly Sample[] Samples =
	{
		new("earthlike-42", 42, ContinentLayout.Earthlike),
		new("pangea-7", 7, ContinentLayout.Pangea),
		new("archipelago-123", 123, ContinentLayout.Archipelago)
	};

	internal static int Run(int resolution, string reportPath)
	{
		if (resolution is not (2 or 4))
		{
			Console.Error.WriteLine("World regression supports resolution 2 (quick) or 4 (production).");
			return 2;
		}
		var results = new List<SampleResult>();
		foreach (Sample sample in Samples)
		{
			var result = new SampleResult { Id = sample.Id, Spec = new WorldSpec { Seed = sample.Seed, Layout = sample.Layout } };
			results.Add(result);
			for (int repeat = 0; repeat < 2; repeat++)
			{
				var run = new RunResult();
				result.Runs.Add(run);
				try
				{
					Generate(result.Spec, resolution, run);
					if (repeat == 1) CompareHashes(result.Runs[0].Hashes, run.Hashes);
					Console.WriteLine($"[WORLD-REGRESSION] {sample.Id} run={repeat + 1} PASS "
						+ $"build={run.BuildMilliseconds:F0}ms land={run.Metrics["landFraction"]:F4} "
						+ $"temp={run.Metrics["temperatureGrade"]:F2} rain={run.Metrics["rainfallGrade"]:F2}");
				}
				catch (Exception error)
				{
					run.Error = error.ToString();
					Console.Error.WriteLine($"[WORLD-REGRESSION] {sample.Id} run={repeat + 1} FAIL stage={run.Stage}: {error}");
					break;
				}
			}
		}
		bool passed = results.All(result => result.Runs.Count == 2 && result.Runs.All(run => run.Error == null));
		string path = Path.GetFullPath(reportPath);
		Directory.CreateDirectory(Path.GetDirectoryName(path));
		File.WriteAllText(path, JsonSerializer.Serialize(new
		{
			SchemaVersion = 1, CreatedUtc = DateTimeOffset.UtcNow, Passed = passed, Resolution = resolution,
			Runtime = RuntimeInformation.FrameworkDescription, OS = RuntimeInformation.OSDescription,
			Architecture = RuntimeInformation.ProcessArchitecture.ToString(), ProcessorCount = Environment.ProcessorCount,
			Samples = results
		}, Json));
		Console.WriteLine($"[WORLD-REGRESSION] report={path} {(passed ? "PASS" : "FAIL")}");
		return passed ? 0 : 1;
	}

	static void Generate(WorldSpec spec, int resolution, RunResult run)
	{
		var watch = Stopwatch.StartNew();
		var job = new WorldGenerationJob();
		long stageStart = Stopwatch.GetTimestamp();
		job.Signal += signal =>
		{
			if (signal.Kind is not (WorkSignalKind.StageStarted or WorkSignalKind.JobCompleted)) return;
			if (run.Stage != null) run.StageMilliseconds[run.Stage] = Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds;
			run.Stage = signal.StageId;
			stageStart = Stopwatch.GetTimestamp();
		};
		var input = spec.Copy();
		var facts = job.Run(input, new WorldGenerationOptions(resolution), default).Source.Facts;
		run.BuildMilliseconds = watch.Elapsed.TotalMilliseconds;
		run.Stage = "snapshot-validation";
		var snapshot = GeographySnapshotCapture.Capture(facts, Guid.Parse("00000000-0000-0000-0000-000000000001"), "Regression", "",
			DateTimeOffset.UnixEpoch, "world-regression-v1");
		run.Stage = "metrics";
		run.Metrics = Measure(facts);
		ValidateMetrics(run.Metrics);
		if (spec.Layout != ContinentLayout.Archipelago)
			Require(run.Metrics["riverCells"] > 0, "hydrology: continental samples must contain rivers");
		ValidateEnvironment(facts);
		run.Stage = "fingerprints";
		run.Hashes = new Dictionary<string, string>
		{
			["grid"] = Fingerprint(snapshot.Grid),
			["plate"] = Fingerprint(new { snapshot.Surface, snapshot.Tectonics }),
			["terrain"] = Fingerprint(snapshot.Terrain),
			// 保持 v1 指纹的字段和顺序。土壤评价由本世界查询规则提供，不属于七列存档。
			["climate"] = Fingerprint(new
			{
				Cells = snapshot.Environment.Cells.Select(c => new
				{
					c.Terrain, c.Elevation, c.Temperature, c.Rainfall, c.Seasons, c.WetSeason, c.Koppen,
					Soil = facts.Rules.Soil(c),
				}),
				snapshot.Environment.Circulation,
			}),
			["hydrology"] = Fingerprint(snapshot.Hydrology),
			["index"] = Fingerprint(snapshot.QueryIndex),
			["biomes"] = Fingerprint(facts.EnvironmentByCell.Select(cell => cell.Koppen).ToArray())
		};
		run.Stage = "determinism";
	}

	static Dictionary<string, double> Measure(WorldFacts facts)
	{
		int cells = facts.HeightM.Length;
		var heights = facts.HeightM.ToArray();
		Array.Sort(heights);
		return new Dictionary<string, double>
		{
			["cells"] = cells,
			["landFraction"] = facts.FinalLand.Count(land => land) / (double)cells,
			["landmasses"] = facts.FinalLandmassCount,
			["heightP10M"] = heights[(int)((cells - 1) * .1)],
			["heightP50M"] = heights[(cells - 1) / 2],
			["heightP90M"] = heights[(int)((cells - 1) * .9)],
			["temperatureGrade"] = facts.EnvironmentByCell.Average(value => (double)value.Temperature),
			["rainfallGrade"] = facts.EnvironmentByCell.Average(value => (double)value.Rainfall),
			["riverCells"] = facts.Rivers.IsRiver.Count(value => value),
			["riverOutlets"] = facts.RiverTopology.Outlets.Count,
			["basinCount"] = facts.Basins.BasinCount,
			["lakeCount"] = facts.Lakes.LakeCount,
			["spatialLandSources"] = facts.SpatialIndex.NearestLandmassId.Distinct().Count(value => value >= 0),
			["spatialRiverSources"] = facts.SpatialIndex.NearestRiverCell.Distinct().Count(value => value >= 0)
		};
	}

	static void ValidateMetrics(IReadOnlyDictionary<string, double> metrics)
	{
		foreach (var metric in metrics)
			Require(double.IsFinite(metric.Value), $"metrics.{metric.Key}: nonfinite value {metric.Value}");
		// These are broad sanity bounds, not an Earth calibration or an automatically accepted golden baseline.
		InRange(metrics["landFraction"], .01, .95, "terrain.landFraction");
		InRange(metrics["temperatureGrade"], 0, 6, "climate.temperatureGrade");
		InRange(metrics["rainfallGrade"], 0, 6, "climate.rainfallGrade");
		Require(metrics["basinCount"] > 0 && metrics["lakeCount"] == 0, "hydrology: expected basins without lakes");
		Require(metrics["spatialLandSources"] > 0 && metrics["spatialRiverSources"] >= 0,
			"index: land/river source labels are invalid");
		Require(metrics["riverCells"] >= 0 && metrics["riverOutlets"] >= 0
			&& ((metrics["riverCells"] == 0) == (metrics["riverOutlets"] == 0)),
			"hydrology: river cells and outlets must both be empty or both present");
	}

	static void ValidateEnvironment(WorldFacts facts)
	{
		for (int i = 0; i < facts.EnvironmentByCell.Count; i++)
		{
			var cell = facts.EnvironmentByCell[i];
			Require((cell.Elevation != ElevationLevel.Ocean) == facts.FinalLand[i], "海陆与海拔等级不一致");
			if (cell.Koppen is not { } type) continue;
			Require(KoppenRegions.Classify(cell.Temperature, cell.Rainfall, cell.Seasons, cell.WetSeason) == type,
				"柯本类型与环境等级不一致");
		}
	}

	static void InRange(double value, double minimum, double maximum, string name)
		=> Require(double.IsFinite(value) && value >= minimum && value <= maximum,
			$"{name}: actual={value:R}, allowed=[{minimum:R}, {maximum:R}]");

	static void CompareHashes(IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string> actual)
	{
		foreach (var stage in expected)
			Require(actual.TryGetValue(stage.Key, out string hash) && hash == stage.Value,
				$"determinism.{stage.Key}: first={stage.Value}, repeat={hash ?? "missing"}");
	}

	internal static string Fingerprint<T>(T value)
	{
		using var hash = SHA256.Create();
		using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
		// Hash logical snapshot data only; generated IDs, timestamps and timings are deliberately excluded.
		JsonSerializer.Serialize(stream, value, Json);
		stream.FlushFinalBlock();
		return Convert.ToHexString(hash.Hash);
	}

	static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}

	internal static void RejectsInvalidMetricsAndFingerprintDrift()
	{
		var metrics = new Dictionary<string, double>
		{
			["landFraction"] = .3, ["temperatureGrade"] = 3,
			["rainfallGrade"] = 4, ["riverCells"] = 5, ["riverOutlets"] = 1,
			["basinCount"] = 2, ["lakeCount"] = 0, ["spatialLandSources"] = 1, ["spatialRiverSources"] = 5
		};
		ValidateMetrics(metrics);
		foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, 0, 1 })
		{
			metrics["landFraction"] = invalid;
			Program.Throws(() => ValidateMetrics(metrics), "Invalid land fraction accepted.");
		}
		string first = Fingerprint(new[] { 1f, 2f });
		Program.True(first == Fingerprint(new[] { 1f, 2f }), "Identical fields have different fingerprints.");
		Program.True(first != Fingerprint(new[] { 1f, 3f }), "A changed field kept its fingerprint.");
		Program.Throws(() => CompareHashes(new Dictionary<string, string> { ["terrain"] = first },
			new Dictionary<string, string> { ["terrain"] = "changed" }), "Drift did not fail verification.");
	}

	sealed record Sample(string Id, int Seed, ContinentLayout Layout);
	sealed class SampleResult
	{
		public string Id { get; init; }
		public WorldSpec Spec { get; init; }
		public List<RunResult> Runs { get; } = new();
	}
	sealed class RunResult
	{
		public string Stage { get; set; }
		public string Error { get; set; }
		public double BuildMilliseconds { get; set; }
		public Dictionary<string, double> StageMilliseconds { get; } = new();
		public Dictionary<string, double> Metrics { get; set; } = new();
		public Dictionary<string, string> Hashes { get; set; } = new();
	}
}
