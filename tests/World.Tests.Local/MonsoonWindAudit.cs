using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using H3 = World.Utils.H3.H3;

namespace World.Tests;

/// <summary>只读诊断真实生产月风；报告反转覆盖、连续海岸区域及热力必要性，不调整生产参数。</summary>
static class MonsoonWindAudit
{
	sealed record Coast(int Sea, int Land, ulong LandId, Vector3 Midpoint, Vector3 Inward,
		double Latitude, double Longitude, double LengthKm, double LandmassAreaKm2, string Facing);
	sealed record History(Vector3[][] Surface, Vector3[][] Low)
	{
		internal Vector3[][] For(WindKind kind) => kind == WindKind.Surface ? Surface : Low;
		internal static History Empty() => new(new Vector3[12][], new Vector3[12][]);
	}
	sealed record Attribution(History Total, History Background, History Thermal, double ReplayError);
	sealed record Observation(Coast Coast, WindKind Kind, MonsoonWindMetrics.Season Total,
		MonsoonWindMetrics.Season Background, MonsoonWindMetrics.Season Thermal, float[] MonthlyInward)
	{
		internal bool ThermalRequired => Total.StrictReversal && !Background.StrictReversal;
	}
	sealed record Summary(string Group, string Kind, int Edges, double CoastKm, double ActiveShare,
		double DirectionReversalShare, double CoastNormalReversalShare, double StrictReversalShare,
		double BackgroundStrictReversalShare, double ThermalRequiredShare, double ThermalOnlyCoastReversalShare,
		double MeanWinterSpeed, double MeanSummerSpeed, double MeanWinterInward, double MeanSummerInward,
		double? MeanActiveTurnDegrees, double ThermalWinterInward, double ThermalSummerInward,
		double BackgroundWinterInward, double BackgroundSummerInward);
	sealed record Cluster(string Kind, int CoastalCells, double CoastKm, double CenterLatitude, double CenterLongitude,
		double MinimumLatitude, double MaximumLatitude, double MeanTurnDegrees, double WinterInward, double SummerInward);
	sealed record SampleResult(string Name, int Seed, int Cells, int EligibleCoastEdges, double WindReplayError,
		Summary[] Summaries, Cluster[] ThermalRequiredClusters, string CoastCsv);

	internal static int Run()
	{
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		string output = Path.GetFullPath("tests/World.Tests.Local/bin/monsoon");
		Directory.CreateDirectory(output);
		Console.WriteLine("[MONSOON] H3 res4, production sculpting round 1, default Earth rotation, no parameter changes.");
		Console.WriteLine("[MONSOON] Coastal vectors = adjacent sea/land mean projected onto edge midpoint tangent plane.");
		Console.WriteLine("[MONSOON] Eligible coast: 5-50 degrees N/S. DJF/JJA vector means, seasons follow hemisphere.");
		Console.WriteLine("[MONSOON] Strict: both speeds >=0.05, turn >=120 deg, winter inward <-0.02, summer inward >0.02. Speeds are 0-1 proxies, NOT m/s.");
		var results = new List<SampleResult>();
		foreach (var sample in new[] { (Layout: ContinentLayout.Earthlike, Seed: 42),
			(Layout: ContinentLayout.Pangea, Seed: 7), (Layout: ContinentLayout.Archipelago, Seed: 123) })
			results.Add(RunSample(sample.Layout, sample.Seed, output));
		string report = Path.Combine(output, "report.json");
		File.WriteAllText(report, JsonSerializer.Serialize(new
		{
			SchemaVersion = 1, Resolution = 4, SculptingRound = 1, RotationSpeed = 1,
			SeasonalSpeedThreshold = MonsoonWindMetrics.MinimumSeasonalSpeed,
			CoastNormalThreshold = MonsoonWindMetrics.MinimumCoastNormalSpeed,
			TurnThresholdDegrees = MonsoonWindMetrics.MinimumTurnDegrees,
			SpeedUnits = "dimensionless 0-1 display proxy; no physical m/s or rainfall qualification",
			SeasonWindows = "DJF/JJA vector means; hemisphere-dependent summer/winter",
			ThermalRequiredMeaning = "strict total-wind reversal disappears with background-only forcing; nonlinear saturated component winds are not additive",
			Samples = results,
		}, new JsonSerializerOptions { WriteIndented = true }));
		Console.WriteLine($"[MONSOON] Completed measurement; report={report}");
		return 0;
	}

	static SampleResult RunSample(ContinentLayout layout, int seed, string output)
	{
		Console.WriteLine($"[MONSOON] Generating {layout} seed={seed}...");
		var spec = new WorldSpec { Layout = layout, Seed = seed };
		var simulation = new WorldGenSimulation(4, 2f);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, CancellationToken.None);
		var sculpting = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var candidate = sculpting.PrepareNext(CancellationToken.None);
		sculpting.Commit(candidate);
		simulation.Publish(candidate.Presentation);
		var grid = ClimateGrid.From(simulation.Ball, simulation.Terrain, simulation.Facts.SeaLevelM);
		var coast = BuildCoasts(simulation.Ball, grid, simulation.Facts);
		Program.True(coast.Length > 0, "真实样本必须有可测海岸");
		var attribution = BuildAttribution(simulation.Facts, grid, spec.Climate, coast);
		var observations = Observe(coast, attribution);
		var summaries = SummarizeGroups(observations).ToArray();
		var clusters = new[] { WindKind.Surface, WindKind.Low }.SelectMany(kind =>
			FindThermalRequiredClusters(observations.Where(row => row.Kind == kind).ToArray(), grid))
			.ToArray();
		string csv = Path.Combine(output, $"{layout.ToString().ToLowerInvariant()}-{seed}-coast.csv");
		WriteCoastCsv(csv, observations);
		Console.WriteLine($"[MONSOON] {layout} seed={seed}, eligible edges={coast.Length}, wind replay error={attribution.ReplayError:E2}");
		Console.WriteLine("  kind     region       angle>=120  winter-off/summer-on  strict    thermal-required   inward winter/summer");
		foreach (var row in summaries.Where(row => row.Group is "N/all" or "S/all"))
			Console.WriteLine($"  {row.Kind,-8} {row.Group,-12} {row.DirectionReversalShare,8:P1} {row.CoastNormalReversalShare,14:P1}" +
				$"       {row.StrictReversalShare,7:P1}       {row.ThermalRequiredShare,7:P1}          {row.MeanWinterInward,7:F3}/{row.MeanSummerInward:F3}");
		foreach (var cluster in clusters)
			Console.WriteLine($"  thermal-required {cluster.Kind}: {cluster.CoastalCells} connected coastal cells, {cluster.CoastKm:F0} km," +
				$" center={cluster.CenterLatitude:F1},{cluster.CenterLongitude:F1}, turn={cluster.MeanTurnDegrees:F0} deg," +
				$" inward W/S={cluster.WinterInward:F3}/{cluster.SummerInward:F3}");
		return new SampleResult(layout.ToString(), seed, grid.Count, coast.Length, attribution.ReplayError, summaries, clusters, csv);
	}

	static Coast[] BuildCoasts(Ball ball, ClimateGrid grid, WorldFacts facts)
	{
		var areas = new double[facts.FinalLandmassCount];
		for (int cell = 0; cell < grid.Count; cell++)
			if (grid.Land[cell]) areas[facts.FinalLandmassId[cell]] += H3.CellAreaKm2(ball.CellIds[cell]);
		var vertexCache = new Dictionary<int, ulong[]>();
		ulong[] Vertices(int cell)
		{
			if (!vertexCache.TryGetValue(cell, out var vertices)) vertexCache[cell] = vertices = H3.CellToVertexes(ball.CellIds[cell]);
			return vertices;
		}
		var result = new List<Coast>();
		for (int cell = 0; cell < grid.Count; cell++)
		foreach (int neighbor in grid.Neighbors[cell])
		{
			if (neighbor <= cell || grid.Land[cell] == grid.Land[neighbor]) continue;
			int land = grid.Land[cell] ? cell : neighbor, sea = grid.Land[cell] ? neighbor : cell;
			var midpoint = (grid.Dirs[land] + grid.Dirs[sea]).Normalized();
			double latitude = Math.Asin(midpoint.Y) * 180.0 / Math.PI;
			if (Math.Abs(latitude) < 5 || Math.Abs(latitude) > 50) continue;
			var shared = Vertices(cell).Intersect(Vertices(neighbor)).ToArray();
			Program.True(shared.Length == 2, "海岸边必须有两个共享顶点");
			var first = ball.Vertices.PositionOf(shared[0]).Normalized();
			var second = ball.Vertices.PositionOf(shared[1]).Normalized();
			double length = grid.RadiusKm * Math.Atan2(first.Cross(second).Length(), first.Dot(second));
			var inward = (grid.Dirs[land] - grid.Dirs[sea]).Normalized();
			var north = TangentField.NorthTangent(midpoint);
			float inwardEast = inward.Dot(TangentField.EastTangent(midpoint, north));
			float inwardPoleward = inward.Dot(north) * (latitude >= 0 ? 1 : -1);
			string facing = Math.Abs(inwardEast) > Math.Abs(inwardPoleward)
				? inwardEast < 0 ? "east-coast" : "west-coast"
				: inwardPoleward > 0 ? "equator-facing" : "pole-facing";
			result.Add(new Coast(sea, land, ball.CellIds[land], midpoint, inward, latitude,
				Math.Atan2(midpoint.Z, midpoint.X) * 180.0 / Math.PI, length,
				areas[facts.FinalLandmassId[land]], facing));
		}
		return result.ToArray();
	}

	static Vector3[] SampleCoastalWind(Vector3[] wind, Coast[] coast) => coast.Select(edge =>
	{
		var mean = (wind[edge.Sea] + wind[edge.Land]) * 0.5f;
		return mean - edge.Midpoint * mean.Dot(edge.Midpoint);
	}).ToArray();

	static Attribution BuildAttribution(WorldFacts facts, ClimateGrid grid, ClimateSpec spec, Coast[] coast)
	{
		Program.True(facts.Wind.MonthCount == 12, "本诊断按 12 个月的 DJF/JJA 定义季节");
		var total = History.Empty(); var background = History.Empty(); var thermal = History.Empty();
		var geometry = DiagnosticWindModel.BuildGeometry(grid, spec);
		var insolation = MonthlyInsolation.BuildYear(12, spec.ObliquityDeg);
		var zonal = new float[grid.Count]; var regional = new float[grid.Count];
		var zonalGradient = new Vector3[grid.Count]; var regionalGradient = new Vector3[grid.Count];
		var zeroGradient = new Vector3[grid.Count];
		double replayError = 0;
		for (int month = 0; month < 12; month++)
		{
			var model = new PlanetaryPressureBackground(insolation[month].DeclinationRad * (double)spec.PressureBeltShiftFactor);
			for (int cell = 0; cell < grid.Count; cell++)
			{
				zonal[cell] = (float)model.EvaluateHpa(grid.LatRad(cell));
				regional[cell] = facts.PressureMonthlyHpa[month][cell] - zonal[cell];
			}
			DiagnosticWindModel.BuildGradients(geometry, grid.Count, zonal, regional, zonalGradient, regionalGradient);
			var control = DiagnosticWindModel.Compute(geometry, grid, spec, zonalGradient, regionalGradient, CancellationToken.None);
			for (int cell = 0; cell < grid.Count; cell++)
			{
				replayError = Math.Max(replayError, (control.Surface[cell] - facts.Wind.Surface.Monthly[month][cell]).Length());
				replayError = Math.Max(replayError, (control.Low[cell] - facts.Wind.Low.Monthly[month][cell]).Length());
			}
			total.Surface[month] = SampleCoastalWind(facts.Wind.Surface.Monthly[month], coast);
			total.Low[month] = SampleCoastalWind(facts.Wind.Low.Monthly[month], coast);
			var backgroundOnly = DiagnosticWindModel.Compute(geometry, grid, spec, zonalGradient, zeroGradient, CancellationToken.None);
			background.Surface[month] = SampleCoastalWind(backgroundOnly.Surface, coast);
			background.Low[month] = SampleCoastalWind(backgroundOnly.Low, coast);
			var thermalOnly = DiagnosticWindModel.Compute(geometry, grid, spec, zeroGradient, regionalGradient, CancellationToken.None);
			thermal.Surface[month] = SampleCoastalWind(thermalOnly.Surface, coast);
			thermal.Low[month] = SampleCoastalWind(thermalOnly.Low, coast);
		}
		Program.Near(replayError, 0, 0, "诊断重放必须与真实生产月风逐位一致");
		return new Attribution(total, background, thermal, replayError);
	}

	static Observation[] Observe(Coast[] coast, Attribution attribution)
	{
		var observations = new List<Observation>();
		foreach (var kind in new[] { WindKind.Surface, WindKind.Low })
		for (int edge = 0; edge < coast.Length; edge++)
		{
			var face = coast[edge];
			MonsoonWindMetrics.Season Measure(History history)
			{
				var monthly = history.For(kind);
				return MonsoonWindMetrics.Measure(MonsoonWindMetrics.SeasonalMean(monthly, edge, face.Latitude >= 0, false),
					MonsoonWindMetrics.SeasonalMean(monthly, edge, face.Latitude >= 0, true), face.Inward);
			}
			observations.Add(new Observation(face, kind, Measure(attribution.Total), Measure(attribution.Background), Measure(attribution.Thermal),
				Enumerable.Range(0, 12).Select(month => attribution.Total.For(kind)[month][edge].Dot(face.Inward)).ToArray()));
		}
		return observations.ToArray();
	}

	static IEnumerable<Summary> SummarizeGroups(Observation[] observations)
	{
		foreach (var kind in new[] { WindKind.Surface, WindKind.Low })
		foreach (bool north in new[] { true, false })
		{
			var hemisphere = observations.Where(row => row.Kind == kind && (row.Coast.Latitude >= 0) == north).ToArray();
			string prefix = north ? "N/" : "S/";
			var groups = new List<(string Name, Observation[] Rows)>
			{
				(prefix + "all", hemisphere),
				(prefix + "mainland>=100000km2", hemisphere.Where(row => row.Coast.LandmassAreaKm2 >= 100000).ToArray()),
			};
			foreach (string facing in new[] { "east-coast", "west-coast", "equator-facing", "pole-facing" })
				groups.Add((prefix + facing, hemisphere.Where(row => row.Coast.Facing == facing).ToArray()));
			foreach (var band in new[] { (Lower: 5, Upper: 20), (Lower: 20, Upper: 35), (Lower: 35, Upper: 50) })
				groups.Add(($"{prefix}{band.Lower}-{band.Upper}", hemisphere.Where(row => Math.Abs(row.Coast.Latitude) >= band.Lower
					&& Math.Abs(row.Coast.Latitude) < band.Upper).ToArray()));
			foreach (var (name, rows) in groups)
			{
				if (rows.Length == 0) continue;
				double length = rows.Sum(row => row.Coast.LengthKm);
				double Mean(Func<Observation, double> value) => rows.Sum(row => value(row) * row.Coast.LengthKm) / length;
				double Share(Func<Observation, bool> includes) => Mean(row => includes(row) ? 1 : 0);
				var active = rows.Where(row => row.Total.Active).ToArray();
				double? meanAngle = active.Length == 0 ? null : active.Sum(row => row.Total.TurnDegrees.Value * row.Coast.LengthKm)
					/ active.Sum(row => row.Coast.LengthKm);
				yield return new Summary(name, kind.ToString(), rows.Length, length, Share(row => row.Total.Active),
					Share(row => row.Total.DirectionReversed), Share(row => row.Total.CoastNormalReversed), Share(row => row.Total.StrictReversal),
					Share(row => row.Background.StrictReversal), Share(row => row.ThermalRequired), Share(row => row.Thermal.CoastNormalReversed),
					Mean(row => row.Total.WinterSpeed), Mean(row => row.Total.SummerSpeed), Mean(row => row.Total.WinterInward),
					Mean(row => row.Total.SummerInward), meanAngle, Mean(row => row.Thermal.WinterInward), Mean(row => row.Thermal.SummerInward),
					Mean(row => row.Background.WinterInward), Mean(row => row.Background.SummerInward));
			}
		}
	}

	static IEnumerable<Cluster> FindThermalRequiredClusters(Observation[] observations, ClimateGrid grid)
	{
		var rowsByCell = observations.Where(row => row.ThermalRequired).ToLookup(row => row.Coast.Land);
		var unvisited = rowsByCell.Select(group => group.Key).ToHashSet();
		var clusters = new List<Cluster>();
		while (unvisited.Count > 0)
		{
			int seed = unvisited.First();
			unvisited.Remove(seed);
			var queue = new Queue<int>(); queue.Enqueue(seed);
			var rows = new List<Observation>();
			int cells = 0;
			while (queue.TryDequeue(out int cell))
			{
				cells++;
				rows.AddRange(rowsByCell[cell]);
				foreach (int neighbor in grid.Neighbors[cell]) if (unvisited.Remove(neighbor)) queue.Enqueue(neighbor);
			}
			double length = rows.Sum(row => row.Coast.LengthKm);
			var center = rows.Aggregate(Vector3.Zero, (sum, row) => sum + row.Coast.Midpoint * (float)row.Coast.LengthKm).Normalized();
			clusters.Add(new Cluster(rows[0].Kind.ToString(), cells, length, Math.Asin(center.Y) * 180 / Math.PI,
				Math.Atan2(center.Z, center.X) * 180 / Math.PI, rows.Min(row => row.Coast.Latitude), rows.Max(row => row.Coast.Latitude),
				rows.Sum(row => row.Total.TurnDegrees.Value * row.Coast.LengthKm) / length,
				rows.Sum(row => row.Total.WinterInward * row.Coast.LengthKm) / length,
				rows.Sum(row => row.Total.SummerInward * row.Coast.LengthKm) / length));
		}
		return clusters.OrderByDescending(cluster => cluster.CoastKm).Take(3);
	}

	static void WriteCoastCsv(string path, Observation[] observations)
	{
		var text = new StringBuilder("land_cell,latitude,longitude,coast_km,landmass_km2,facing,kind,winter_speed,summer_speed,turn_deg,winter_inward,summer_inward,strict,thermal_required,background_strict,background_winter_inward,background_summer_inward,thermal_winter_inward,thermal_summer_inward");
		for (int month = 1; month <= 12; month++) text.Append($",m{month}_inward");
		text.AppendLine();
		foreach (var row in observations)
		{
			var coast = row.Coast; var wind = row.Total;
			text.Append($"{coast.LandId:x},{coast.Latitude:F6},{coast.Longitude:F6},{coast.LengthKm:F6},{coast.LandmassAreaKm2:F3},{coast.Facing},{row.Kind},");
			text.Append($"{wind.WinterSpeed:F6},{wind.SummerSpeed:F6},{wind.TurnDegrees:F4},{wind.WinterInward:F6},{wind.SummerInward:F6},{wind.StrictReversal},{row.ThermalRequired},");
			text.Append($"{row.Background.StrictReversal},{row.Background.WinterInward:F6},{row.Background.SummerInward:F6},{row.Thermal.WinterInward:F6},{row.Thermal.SummerInward:F6}");
			foreach (float monthly in row.MonthlyInward) text.Append($",{monthly:F6}");
			text.AppendLine();
		}
		File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
	}
}
