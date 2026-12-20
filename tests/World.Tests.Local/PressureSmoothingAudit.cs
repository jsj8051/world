using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

/// <summary>在测试侧用正常计算缓冲中的平滑前响应重组消融对照；不添加生产开关。</summary>
static class PressureSmoothingAudit
{
	sealed record Coast(int Land, int Sea, int Row, int Facing, Vector3 Midpoint, Vector3 Inward);
	sealed record Result(int StepDegrees, string Layout, string Treatment, double LandThermalPressureRangeHpa,
		double CoastThermalGradientP95Ms2, double CoastSurfaceWindJumpP95, double MeanLandSurfaceSpeedProxy,
		double LandSurfaceSaturatedPercent, double MatchedStrictPercent, double MatchedNormalReversalPercent,
		double MatchedThermalEffectOnSeasonalWind, double ControlPressureError, double ControlWindError);

	internal static int Run()
	{
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		var results = new List<Result>();
		foreach (int step in new[] { 2, 1 })
		{
			var geometry = new ControlledClimateGrid(step);
			var coarse = CoarseLayer.Identity(geometry.Build(ControlledClimateGrid.Layouts[0]));
			foreach (var layout in ControlledClimateGrid.Layouts)
				results.AddRange(Compare(geometry, geometry.Build(layout), coarse, layout.Name));
		}
		string directory = Path.GetFullPath("tests/World.Tests.Local/bin/pressure-smoothing");
		Directory.CreateDirectory(directory);
		string report = Path.Combine(directory, "report.json");
		File.WriteAllText(report, JsonSerializer.Serialize(new
		{
			SchemaVersion = 1,
			Scope = "same controlled dry input and default climate parameters; compare normal 650km convolution plus fine smoothing against raw per-cell thermal pressure; latitude-reference construction unchanged",
			RawConstruction = "Identity coarse mapping: read the normal workspace CoarseAnomaly before convolution; final pressure = normal background minus raw anomaly. No temperature override or production switch.",
			GradientUnits = "m/s^2, pressure potential acceleration from production DiagnosticWindModel.BuildGradients",
			WindUnits = "0-1 display proxies; saturated means magnitude >0.95; never interpret as physical wind speed",
			MatchedCoasts = "east/west coast at 10-40 degrees N/S; equal weight per latitude row and coast facing",
			Results = results,
		}, new JsonSerializerOptions { WriteIndented = true }));
		Console.WriteLine($"[SMOOTHING] report={report}");
		return 0;
	}

	static IEnumerable<Result> Compare(ControlledClimateGrid geometry, ClimateGrid grid, CoarseLayer coarse, string layout)
	{
		Console.WriteLine($"[SMOOTHING] {geometry.StepDegrees} deg / {layout}...");
		var spec = new ClimateSpec();
		var basis = new TemperatureModel(); basis.Compute(grid, spec, coastalWarmth: null);
		var monthly = new MonthlyClimate();
		monthly.Compute(grid, spec, basis.AnnualC, coastalWarmth: null, seed: 42, coarse);
		var pressure = PressureFieldModel.Create(grid, spec, coarse);
		var workspace = pressure.CreateWorkspace();
		var insolation = MonthlyInsolation.BuildYear(12, spec.ObliquityDeg);
		var windGeometry = DiagnosticWindModel.BuildGeometry(grid, spec);
		var coasts = BuildCoasts(geometry, grid);
		var paired = coasts.Select((edge, index) => (edge, index)).Where(item => item.edge.Facing != 0
			&& Math.Abs(geometry.LatitudeDeg(item.edge.Row)) >= 10 && Math.Abs(geometry.LatitudeDeg(item.edge.Row)) <= 40)
			.GroupBy(item => (item.edge.Row, item.edge.Facing)).Select(group => group.Select(item => item.index).ToArray()).ToArray();
		var histories = new[] { new Vector3[12][], new Vector3[12][] };
		var backgroundHistory = new Vector3[12][];
		var rangeMin = new[] { Enumerable.Repeat(float.PositiveInfinity, grid.Count).ToArray(), Enumerable.Repeat(float.PositiveInfinity, grid.Count).ToArray() };
		var rangeMax = new[] { Enumerable.Repeat(float.NegativeInfinity, grid.Count).ToArray(), Enumerable.Repeat(float.NegativeInfinity, grid.Count).ToArray() };
		var gradientValues = new[] { new List<float>(), new List<float>() };
		var coastJumps = new[] { new List<float>(), new List<float>() };
		var speedSum = new double[2]; var saturatedArea = new double[2];
		var seaLevel = new float[grid.Count]; var normalPressure = new float[grid.Count]; var zonal = new float[grid.Count];
		var thermal = new float[grid.Count]; var zero = new Vector3[grid.Count];
		var zonalGradient = new Vector3[grid.Count]; var regionalGradient = new Vector3[grid.Count];
		double pressureError = 0, windError = 0;
		Vector3[] Sample(Vector3[] wind) => coasts.Select(edge =>
		{
			var value = (wind[edge.Land] + wind[edge.Sea]) * 0.5f;
			return value - edge.Midpoint * value.Dot(edge.Midpoint);
		}).ToArray();
		for (int month = 0; month < 12; month++)
		{
			PressureTemperatureInput.BuildMonth(grid, spec, monthly.MonthTempC[month], seaLevel);
			pressure.BuildMonth(seaLevel, insolation[month].DeclinationRad, normalPressure, workspace, zonalHpa: zonal);
			for (int cell = 0; cell < grid.Count; cell++)
				pressureError = Math.Max(pressureError, Math.Abs(normalPressure[cell] - monthly.MonthPressureHpa[month][cell]));
			for (int treatment = 0; treatment < 2; treatment++)
			{
				for (int cell = 0; cell < grid.Count; cell++)
				{
					// Identity coarse view preserves the exact production per-cell thermal forcing before convolution.
					thermal[cell] = treatment == 0 ? normalPressure[cell] - zonal[cell] : -workspace.CoarseAnomaly[cell];
					rangeMin[treatment][cell] = Math.Min(rangeMin[treatment][cell], thermal[cell]);
					rangeMax[treatment][cell] = Math.Max(rangeMax[treatment][cell], thermal[cell]);
				}
				DiagnosticWindModel.BuildGradients(windGeometry, grid.Count, zonal, thermal, zonalGradient, regionalGradient);
				var winds = DiagnosticWindModel.Compute(windGeometry, grid, spec, zonalGradient, regionalGradient, CancellationToken.None);
				histories[treatment][month] = Sample(winds.Surface);
				if (treatment == 0)
				{
					var backgroundWind = DiagnosticWindModel.Compute(windGeometry, grid, spec, zonalGradient, zero, CancellationToken.None);
					backgroundHistory[month] = Sample(backgroundWind.Surface);
					for (int cell = 0; cell < grid.Count; cell++)
						windError = Math.Max(windError, (winds.Surface[cell] - monthly.Wind.Surface.Monthly[month][cell]).Length());
				}
				foreach (var coast in coasts)
				{
					gradientValues[treatment].Add(regionalGradient[coast.Land].Length());
					coastJumps[treatment].Add((winds.Surface[coast.Land] - winds.Surface[coast.Sea]).Length());
				}
				for (int cell = 0; cell < grid.Count; cell++)
				{
					Program.True(winds.Surface[cell].IsFinite(), "消融风场必须有限");
					if (!grid.Land[cell]) continue;
					float speed = winds.Surface[cell].Length();
					speedSum[treatment] += speed * geometry.CellAreaKm2[cell];
					if (speed > 0.95f) saturatedArea[treatment] += geometry.CellAreaKm2[cell];
				}
			}
		}
		Program.Near(pressureError, 0, 0, "基线气压重放必须与正常生产结果一致");
		Program.Near(windError, 0, 0, "基线风场重放必须与正常生产结果一致");
		double landArea = geometry.LandArea(grid);
		for (int treatment = 0; treatment < 2; treatment++)
		{
			double strict = 0, normal = 0, effect = 0;
			foreach (var group in paired)
			{
				double groupStrict = 0, groupNormal = 0, groupEffect = 0;
				foreach (int edge in group)
				{
					bool north = geometry.LatitudeDeg(coasts[edge].Row) >= 0;
					var winter = MonsoonWindMetrics.SeasonalMean(histories[treatment], edge, north, false);
					var summer = MonsoonWindMetrics.SeasonalMean(histories[treatment], edge, north, true);
					var bgWinter = MonsoonWindMetrics.SeasonalMean(backgroundHistory, edge, north, false);
					var bgSummer = MonsoonWindMetrics.SeasonalMean(backgroundHistory, edge, north, true);
					var measured = MonsoonWindMetrics.Measure(winter, summer, coasts[edge].Inward);
					groupStrict += measured.StrictReversal ? 100 : 0;
					groupNormal += measured.CoastNormalReversed ? 100 : 0;
					groupEffect += ((summer - bgSummer) - (winter - bgWinter)).Length();
				}
				strict += groupStrict / group.Length; normal += groupNormal / group.Length; effect += groupEffect / group.Length;
			}
			double pressureRange = Enumerable.Range(0, grid.Count).Where(cell => grid.Land[cell])
				.Sum(cell => (rangeMax[treatment][cell] - rangeMin[treatment][cell]) * geometry.CellAreaKm2[cell]) / landArea;
			var result = new Result(geometry.StepDegrees, layout, treatment == 0 ? "normal-650km-plus-fine" : "no-thermal-smoothing",
				pressureRange, Percentile95(gradientValues[treatment]), Percentile95(coastJumps[treatment]),
				speedSum[treatment] / (12 * landArea), saturatedArea[treatment] / (12 * landArea) * 100,
				strict / paired.Length, normal / paired.Length, effect / paired.Length, pressureError, windError);
			Console.WriteLine($"  {result.Treatment}: thermal P range={result.LandThermalPressureRangeHpa:F3} hPa, coast gradient P95={result.CoastThermalGradientP95Ms2:E3} m/s2," +
				$" wind jump P95={result.CoastSurfaceWindJumpP95:F3}, saturated land={result.LandSurfaceSaturatedPercent:F2}%");
			Console.WriteLine($"    matched strict={result.MatchedStrictPercent:F2}%, coast-normal reversal={result.MatchedNormalReversalPercent:F2}%, thermal seasonal wind effect={result.MatchedThermalEffectOnSeasonalWind:F3}");
			yield return result;
		}
	}

	static double Percentile95(List<float> values)
	{
		values.Sort();
		return values[(int)((values.Count - 1) * 0.95)];
	}

	static Coast[] BuildCoasts(ControlledClimateGrid geometry, ClimateGrid grid)
	{
		var coasts = new List<Coast>();
		for (int cell = 0; cell < grid.Count; cell++)
		foreach (int neighbor in grid.Neighbors[cell])
		{
			if (neighbor <= cell || grid.Land[cell] == grid.Land[neighbor]) continue;
			int land = grid.Land[cell] ? cell : neighbor, sea = grid.Land[cell] ? neighbor : cell;
			int row = land / geometry.Columns;
			var midpoint = (grid.Dirs[land] + grid.Dirs[sea]).Normalized();
			if (Math.Abs(geometry.LatitudeDeg(row)) < 5) continue;
			var inward = (grid.Dirs[land] - grid.Dirs[sea]).Normalized();
			var north = TangentField.NorthTangent(midpoint);
			int facing = cell / geometry.Columns != neighbor / geometry.Columns ? 0
				: inward.Dot(TangentField.EastTangent(midpoint, north)) < 0 ? -1 : 1;
			coasts.Add(new Coast(land, sea, row, facing, midpoint, inward));
		}
		return coasts.ToArray();
	}
}
