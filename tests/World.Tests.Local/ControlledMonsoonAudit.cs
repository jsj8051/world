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
using World.Logic;

namespace World.Tests;

/// <summary>面积、纬带、地表高度及外部热输入完全匹配的破碎化实验；只调用生产气候模型。</summary>
static class ControlledMonsoonAudit
{
	sealed record Coast(int Sea, int Land, int Row, string Facing, double Latitude, double Longitude,
		double LengthKm, Vector3 Midpoint, Vector3 Inward);
	sealed record WindSeries(Vector3[][] Surface, Vector3[][] Low)
	{
		internal static WindSeries Empty() => new(new Vector3[12][], new Vector3[12][]);
		internal Vector3[][] For(WindKind kind) => kind == WindKind.Surface ? Surface : Low;
	}
	sealed record WindObservation(Coast Coast, WindKind Kind, MonsoonWindMetrics.Season Total,
		MonsoonWindMetrics.Season Background, MonsoonWindMetrics.Season Thermal,
		double TotalVectorChange, double ThermalVectorChange, double ThermalEffectOnTotalVectorChange);
	sealed record WindSummary(string Kind, string Scope, int Groups, double StrictPercent,
		double BackgroundStrictPercent, double ThermalRequiredPercent, double ThermalNormalReversalPercent,
		double TotalNormalReversalPercent, double TotalDirectionReversalPercent,
		double ThermalInwardSeasonalChange, double TotalVectorChange, double ThermalVectorChange,
		double ThermalEffectOnTotalVectorChange, double WinterInward, double SummerInward);
	sealed record Result(string Name, int StepDegrees, int Cells, int LandCells, double LandAreaKm2,
		int Landmasses, double MeanLandDistanceKm, double MaximumLandDistanceKm,
		double LandTemperatureRangeC, double MatchedCoastTemperatureRangeC,
		double LandThermalPressureRangeHpa, double MatchedCoastThermalPressureRangeHpa,
		double WindReplayError, WindSummary[] Wind, string FieldsCsv, string CoastCsv);

	internal static int Run()
	{
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		string output = Path.GetFullPath("tests/World.Tests.Local/bin/controlled-monsoon");
		Directory.CreateDirectory(output);
		var results = new List<Result>();
		Console.WriteLine("[CONTROLLED-MONSOON] Same spherical land area and land count in every latitude row; flat land +100m, seabed -1000m.");
		Console.WriteLine("[CONTROLLED-MONSOON] Common dry baseline: no coastal current warmth or wet-cooling input. ClimateSpec defaults unchanged.");
		Console.WriteLine("[CONTROLLED-MONSOON] Exact controls use regular spherical grids, not randomly generated H3 worlds; repeat at 2 and 1 degrees.");
		foreach (int step in new[] { 2, 1 })
		{
			var geometry = new ControlledClimateGrid(step);
			var reference = geometry.Build(ControlledClimateGrid.Layouts[0]);
			var coarse = CoarseLayer.Identity(reference);
			foreach (var layout in ControlledClimateGrid.Layouts)
			{
				var grid = geometry.Build(layout);
				Program.Near(geometry.LandArea(grid), geometry.LandArea(reference), 0, "受控陆地面积必须精确一致");
				results.Add(RunCase(geometry, grid, coarse, layout.Name, output));
			}
		}
		string report = Path.Combine(output, "report.json");
		File.WriteAllText(report, JsonSerializer.Serialize(new
		{
			SchemaVersion = 1, Grid = "regular latitude-longitude spherical grid, 2 and 1 degrees",
			Controls = "same land area in every latitude row, latitude extent -50..50, land +100m, seabed -1000m, same default ClimateSpec, seed 42",
			Baseline = "TemperatureModel + MonthlyClimate; coastal warmth null, no wet-cooling feedback; all other defaults unchanged",
			MatchedCoast = "10..40 degrees N/S; each latitude row and east/west coast orientation given equal weight, regardless of coastline count",
			DistanceDefinition = "exchange distance proxy used by monthly temperature: max(0, sea-source hops - 1) times global mean neighbor km; not exact shortest geodesic distance",
			Criteria = "DJF/JJA hemisphere-aware vector means; both speed proxies >=0.05, angle >=120 deg, winter offshore >0.02, summer onshore >0.02",
			SpeedUnits = "0-1 display proxy, not m/s; saturated component winds cannot be added",
			Results = results,
		}, new JsonSerializerOptions { WriteIndented = true }));
		Console.WriteLine($"[CONTROLLED-MONSOON] Completed measurement; report={report}");
		return 0;
	}

	static Result RunCase(ControlledClimateGrid geometry, ClimateGrid grid, CoarseLayer coarse, string name, string output)
	{
		Console.WriteLine($"[CONTROLLED-MONSOON] {geometry.StepDegrees} deg / {name}: computing production temperature-pressure-wind chain...");
		var spec = new ClimateSpec();
		var basis = new TemperatureModel();
		basis.Compute(grid, spec, coastalWarmth: null);
		var monthly = new MonthlyClimate();
		monthly.Compute(grid, spec, basis.AnnualC, coastalWarmth: null, seed: 42, coarse);
		var coasts = BuildCoasts(geometry, grid);
		var thermalPressure = new float[12][];
		var backgroundPressure = new float[12][];
		var insolation = MonthlyInsolation.BuildYear(12, spec.ObliquityDeg);
		for (int month = 0; month < 12; month++)
		{
			thermalPressure[month] = new float[grid.Count];
			backgroundPressure[month] = new float[grid.Count];
			var background = new PlanetaryPressureBackground(insolation[month].DeclinationRad * (double)spec.PressureBeltShiftFactor);
			for (int cell = 0; cell < grid.Count; cell++)
			{
				backgroundPressure[month][cell] = (float)background.EvaluateHpa(grid.LatRad(cell));
				thermalPressure[month][cell] = monthly.MonthPressureHpa[month][cell] - backgroundPressure[month][cell];
			}
		}
		var temperatureRange = MonthlyRange(monthly.MonthTempC);
		var pressureRange = MonthlyRange(thermalPressure);
		var observations = MeasureWind(grid, spec, monthly, coasts, backgroundPressure, thermalPressure, out double replayError);
		var wind = SummarizeWind(observations).ToArray();
		double AreaMean(float[] values) => Enumerable.Range(0, grid.Count).Where(cell => grid.Land[cell])
			.Sum(cell => values[cell] * geometry.CellAreaKm2[cell]) / geometry.LandArea(grid);
		double MatchedMean(float[] values) => coasts.Where(IsMatched).GroupBy(edge => (edge.Row, edge.Facing))
			.Average(group => group.Average(edge => (double)values[edge.Land]));
		var land = Enumerable.Range(0, grid.Count).Where(cell => grid.Land[cell]).ToArray();
		string stem = Path.Combine(output, $"{geometry.StepDegrees}deg-{name}");
		WriteFields(stem + "-fields.csv", geometry, grid, temperatureRange, pressureRange);
		WriteCoasts(stem + "-coast.csv", observations);
		var result = new Result(name, geometry.StepDegrees, grid.Count, land.Length, geometry.LandArea(grid),
			ControlledClimateGrid.LandmassCount(grid), land.Sum(cell => Math.Max(0, grid.DistToCoast[cell] - 1)
				* grid.NeighborKm * geometry.CellAreaKm2[cell]) / geometry.LandArea(grid),
			land.Max(cell => Math.Max(0, grid.DistToCoast[cell] - 1) * grid.NeighborKm),
			AreaMean(temperatureRange), MatchedMean(temperatureRange), AreaMean(pressureRange), MatchedMean(pressureRange),
			replayError, wind, stem + "-fields.csv", stem + "-coast.csv");
		Console.WriteLine($"  land area={result.LandAreaKm2:F3} km2, components={result.Landmasses}, land mean/max coast distance={result.MeanLandDistanceKm:F0}/{result.MaximumLandDistanceKm:F0} km");
		Console.WriteLine($"  land temperature annual range={result.LandTemperatureRangeC:F3} C, matched coast={result.MatchedCoastTemperatureRangeC:F3} C");
		Console.WriteLine($"  thermal pressure annual range land={result.LandThermalPressureRangeHpa:F3} hPa, matched coast={result.MatchedCoastThermalPressureRangeHpa:F3} hPa");
		foreach (var row in wind.Where(row => row.Scope == "matched-east-west"))
		{
			Console.WriteLine($"  {row.Kind}: matched strict={row.StrictPercent:F2}%, background={row.BackgroundStrictPercent:F2}%, thermal-required={row.ThermalRequiredPercent:F2}%, thermal normal reversal={row.ThermalNormalReversalPercent:F2}%");
			Console.WriteLine($"    total normal reversal={row.TotalNormalReversalPercent:F2}%, total inward W/S={row.WinterInward:F4}/{row.SummerInward:F4}, thermal effect on seasonal total vector={row.ThermalEffectOnTotalVectorChange:F4}");
		}
		return result;
	}

	static float[] MonthlyRange(float[][] monthly)
	{
		var range = new float[monthly[0].Length];
		for (int cell = 0; cell < range.Length; cell++)
		{
			float minimum = float.PositiveInfinity, maximum = float.NegativeInfinity;
			foreach (var month in monthly) { minimum = Math.Min(minimum, month[cell]); maximum = Math.Max(maximum, month[cell]); }
			range[cell] = maximum - minimum;
		}
		return range;
	}

	static Coast[] BuildCoasts(ControlledClimateGrid geometry, ClimateGrid grid)
	{
		var result = new List<Coast>();
		double stepRad = geometry.StepDegrees * Math.PI / 180.0;
		for (int cell = 0; cell < grid.Count; cell++)
		foreach (int neighbor in grid.Neighbors[cell])
		{
			if (neighbor <= cell || grid.Land[cell] == grid.Land[neighbor]) continue;
			int land = grid.Land[cell] ? cell : neighbor, sea = grid.Land[cell] ? neighbor : cell;
			int row = land / geometry.Columns;
			var midpoint = (grid.Dirs[land] + grid.Dirs[sea]).Normalized();
			double latitude = Math.Asin(midpoint.Y) * 180.0 / Math.PI;
			if (Math.Abs(latitude) < 5 || Math.Abs(latitude) > 50.01) continue;
			var inward = (grid.Dirs[land] - grid.Dirs[sea]).Normalized();
			bool eastWest = cell / geometry.Columns == neighbor / geometry.Columns;
			var north = TangentField.NorthTangent(midpoint);
			string facing = eastWest ? inward.Dot(TangentField.EastTangent(midpoint, north)) < 0 ? "east" : "west"
				: inward.Dot(north) > 0 ? "south" : "north";
			double length = grid.RadiusKm * stepRad * (eastWest ? 1.0 : Math.Cos(latitude * Math.PI / 180.0));
			result.Add(new Coast(sea, land, row, facing, latitude, Math.Atan2(midpoint.Z, midpoint.X) * 180.0 / Math.PI,
				length, midpoint, inward));
		}
		return result.ToArray();
	}

	static bool IsMatched(Coast coast) => coast.Facing is "east" or "west" && Math.Abs(coast.Latitude) >= 10 && Math.Abs(coast.Latitude) <= 40;

	static WindObservation[] MeasureWind(ClimateGrid grid, ClimateSpec spec, MonthlyClimate monthly, Coast[] coasts,
		float[][] backgroundPressure, float[][] thermalPressure, out double replayError)
	{
		var total = WindSeries.Empty(); var background = WindSeries.Empty(); var thermal = WindSeries.Empty();
		var geometry = DiagnosticWindModel.BuildGeometry(grid, spec);
		var backgroundGradient = new Vector3[grid.Count]; var thermalGradient = new Vector3[grid.Count];
		var zero = new Vector3[grid.Count];
		Vector3[] Sample(Vector3[] field) => coasts.Select(edge =>
		{
			var mean = (field[edge.Land] + field[edge.Sea]) * 0.5f;
			return mean - edge.Midpoint * mean.Dot(edge.Midpoint);
		}).ToArray();
		replayError = 0;
		for (int month = 0; month < 12; month++)
		{
			DiagnosticWindModel.BuildGradients(geometry, grid.Count, backgroundPressure[month], thermalPressure[month], backgroundGradient, thermalGradient);
			var control = DiagnosticWindModel.Compute(geometry, grid, spec, backgroundGradient, thermalGradient, CancellationToken.None);
			for (int cell = 0; cell < grid.Count; cell++)
			{
				replayError = Math.Max(replayError, (control.Surface[cell] - monthly.Wind.Surface.Monthly[month][cell]).Length());
				replayError = Math.Max(replayError, (control.Low[cell] - monthly.Wind.Low.Monthly[month][cell]).Length());
			}
			total.Surface[month] = Sample(monthly.Wind.Surface.Monthly[month]);
			total.Low[month] = Sample(monthly.Wind.Low.Monthly[month]);
			var backgroundOnly = DiagnosticWindModel.Compute(geometry, grid, spec, backgroundGradient, zero, CancellationToken.None);
			background.Surface[month] = Sample(backgroundOnly.Surface); background.Low[month] = Sample(backgroundOnly.Low);
			var thermalOnly = DiagnosticWindModel.Compute(geometry, grid, spec, zero, thermalGradient, CancellationToken.None);
			thermal.Surface[month] = Sample(thermalOnly.Surface); thermal.Low[month] = Sample(thermalOnly.Low);
		}
		Program.Near(replayError, 0, 0, "受控诊断重放必须逐位等于生产月风");
		var observations = new List<WindObservation>();
		foreach (var kind in new[] { WindKind.Surface, WindKind.Low })
		for (int edge = 0; edge < coasts.Length; edge++)
		{
			var coast = coasts[edge];
			(Vector3 Winter, Vector3 Summer) Seasons(WindSeries series) => (
				MonsoonWindMetrics.SeasonalMean(series.For(kind), edge, coast.Latitude >= 0, false),
				MonsoonWindMetrics.SeasonalMean(series.For(kind), edge, coast.Latitude >= 0, true));
			MonsoonWindMetrics.Season Measure((Vector3 Winter, Vector3 Summer) seasons) =>
				MonsoonWindMetrics.Measure(seasons.Winter, seasons.Summer, coast.Inward);
			var full = Seasons(total); var backgroundOnly = Seasons(background); var thermalOnly = Seasons(thermal);
			observations.Add(new WindObservation(coast, kind, Measure(full), Measure(backgroundOnly), Measure(thermalOnly),
				(full.Summer - full.Winter).Length(), (thermalOnly.Summer - thermalOnly.Winter).Length(),
				((full.Summer - backgroundOnly.Summer) - (full.Winter - backgroundOnly.Winter)).Length()));
		}
		return observations.ToArray();
	}

	static IEnumerable<WindSummary> SummarizeWind(WindObservation[] observations)
	{
		foreach (var kind in new[] { WindKind.Surface, WindKind.Low })
		foreach (string scope in new[] { "all-coasts-length-weighted", "matched-east-west" })
		{
			var rows = observations.Where(row => row.Kind == kind && (scope != "matched-east-west" || IsMatched(row.Coast))).ToArray();
			var groups = rows.GroupBy(row => (row.Coast.Row, row.Coast.Facing)).ToArray();
			double Mean(Func<WindObservation, double> value) => scope == "matched-east-west"
				? groups.Average(group => group.Average(value))
				: rows.Sum(row => value(row) * row.Coast.LengthKm) / rows.Sum(row => row.Coast.LengthKm);
			double Percent(Func<WindObservation, bool> predicate) => Mean(row => predicate(row) ? 100.0 : 0.0);
			yield return new WindSummary(kind.ToString(), scope, groups.Length, Percent(row => row.Total.StrictReversal),
				Percent(row => row.Background.StrictReversal), Percent(row => row.Total.StrictReversal && !row.Background.StrictReversal),
				Percent(row => row.Thermal.CoastNormalReversed),
				Percent(row => row.Total.CoastNormalReversed), Percent(row => row.Total.DirectionReversed),
				Mean(row => row.Thermal.SummerInward - row.Thermal.WinterInward),
				Mean(row => row.TotalVectorChange), Mean(row => row.ThermalVectorChange), Mean(row => row.ThermalEffectOnTotalVectorChange),
				Mean(row => row.Total.WinterInward), Mean(row => row.Total.SummerInward));
		}
	}

	static void WriteFields(string path, ControlledClimateGrid geometry, ClimateGrid grid, float[] temperature, float[] pressure)
	{
		var text = new StringBuilder("row,column,latitude,longitude,land,distance_from_coast_km,temperature_range_c,thermal_pressure_range_hpa\n");
		for (int cell = 0; cell < grid.Count; cell++)
		{
			int row = cell / geometry.Columns, column = cell % geometry.Columns;
			text.AppendLine($"{row},{column},{geometry.LatitudeDeg(row):F3},{-180 + (column + 0.5) * geometry.StepDegrees:F3},{grid.Land[cell]}," +
				$"{Math.Max(0, grid.DistToCoast[cell] - 1) * grid.NeighborKm:F3},{temperature[cell]:F6},{pressure[cell]:F6}");
		}
		File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
	}

	static void WriteCoasts(string path, WindObservation[] observations)
	{
		var text = new StringBuilder("latitude,longitude,facing,matched,kind,winter_speed,summer_speed,turn_deg,winter_inward,summer_inward,strict,background_strict,thermal_required,thermal_winter_inward,thermal_summer_inward,total_seasonal_vector_change,thermal_only_seasonal_vector_change,thermal_effect_on_total_seasonal_vector_change\n");
		foreach (var row in observations)
			text.AppendLine($"{row.Coast.Latitude:F6},{row.Coast.Longitude:F6},{row.Coast.Facing},{IsMatched(row.Coast)},{row.Kind}," +
				$"{row.Total.WinterSpeed:F6},{row.Total.SummerSpeed:F6},{row.Total.TurnDegrees:F3},{row.Total.WinterInward:F6},{row.Total.SummerInward:F6}," +
				$"{row.Total.StrictReversal},{row.Background.StrictReversal},{row.Total.StrictReversal && !row.Background.StrictReversal}," +
				$"{row.Thermal.WinterInward:F6},{row.Thermal.SummerInward:F6},{row.TotalVectorChange:F6},{row.ThermalVectorChange:F6},{row.ThermalEffectOnTotalVectorChange:F6}");
		File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
	}
}
