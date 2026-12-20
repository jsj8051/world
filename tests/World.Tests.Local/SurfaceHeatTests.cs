using System;
using System.Threading;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class SurfaceHeatTests
{
	internal static void SurfaceStorageAndCoastalExchangeAreIndependent()
	{
		var grid = Grid();
		var spec = new ClimateSpec { AlbedoCoolingC = 0, CoastalHeatExchangePerMonth = 0 };
		foreach (int months in new[] { 1, 6, 12, 24 })
		{
			spec.Months = months;
			var isolated = Solve(grid, spec);
			for (int m = 0; m < months; m++)
				Program.Near(isolated[m][1], isolated[m][4], 1e-5, "Land heat capacity must not depend on distance to sea");
			for (int cell = 0; cell < grid.Count; cell++)
			{
				double sum = 0;
				for (int m = 0; m < months; m++) sum += isolated[m][cell];
				Program.Near(sum / months, 15, 1e-5, "Periodic storage must preserve the annual baseline");
			}
		}
		spec.Months = 12;
		var dry = Solve(grid, spec);
		spec.CoastalHeatExchangePerMonth = 2;
		var coupled = Solve(grid, spec);
		Program.True(Range(coupled, 0) < Range(coupled, 1) && Range(coupled, 1) < Range(coupled, 4), "Ocean, coast and interior must have progressively larger seasonal ranges");
		Program.True(Range(coupled, 1) < Range(dry, 1), "Heat exchange must moderate coastal seasons");
		Program.True(coupled[0][1] > dry[0][1] && coupled[6][1] < dry[6][1], "Ocean exchange must warm coastal winter and cool coastal summer");
		for (int m = 0; m < 12; m++) Program.Near(coupled[m][0], dry[m][0], 1e-6, "Reference ocean is not changed by the one-way coastal approximation");
		for (int cell = 0; cell < grid.Count; cell++)
		{
			double annual = 0;
			for (int m = 0; m < 12; m++) annual += coupled[m][cell] / 12.0;
			Program.Near(annual, 15, 1e-5, "Coastal exchange must not shift the annual baseline");
		}
		Program.True(coupled[7][0] > coupled[6][0] && coupled[6][4] > coupled[7][4], "Ocean summer peak must lag the interior peak");
		foreach (float extreme in new[] { float.MaxValue, float.NaN, float.PositiveInfinity, -1f })
		{
			spec.OceanThermalTimeMonths = extreme;
			spec.LandThermalTimeMonths = extreme;
			spec.CoastalHeatExchangePerMonth = extreme;
			foreach (var row in Solve(grid, spec))
				foreach (float value in row) Program.True(float.IsFinite(value), "Extreme thermal parameters must remain finite");
		}
		spec.OceanThermalTimeMonths = 4;
		spec.LandThermalTimeMonths = 1;
		spec.CoastalHeatExchangePerMonth = 2;
		spec.CoastalHeatExchangeLengthKm = 0;
		var disabled = Solve(grid, spec);
		for (int m = 0; m < 12; m++) Program.Near(disabled[m][1], dry[m][1], 1e-5, "Nonpositive exchange length disables ocean influence");
		spec.CoastalHeatExchangeLengthKm = 500;

		Array.Fill(grid.Land, true);
		var allLand = ClimateGrid.FromArrays(grid.Dirs, grid.Neighbors, grid.Land, grid.HeightM, neighborKm: 500);
		var noSea = Solve(allLand, spec);
		for (int m = 0; m < 12; m++) Program.Near(noSea[m][1], dry[m][1], 1e-5, "No sea source must disable exchange");
	}

	internal static void TemperatureIgnoresPressureOnlySettings()
	{
		var grid = Grid();
		var spec = new ClimateSpec();
		var temperature = new TemperatureModel();
		temperature.Compute(grid, spec, null);
		for (int cell = 1; cell < grid.Count; cell++)
			Program.Near(temperature.AnnualC[cell], temperature.AnnualC[0], 0, "Same latitude and height must have the same background temperature");
		var monthly = Solve(grid, spec);
		spec.PressureThermalGain = 5f;
		spec.PressureThermalSmoothKm = 1000f;
		spec.PressureBeltShiftFactor = 0.6f;
		var pressureSettingsChanged = Solve(grid, spec);
		for (int m = 0; m < 12; m++)
			for (int cell = 0; cell < grid.Count; cell++)
				Program.Near(monthly[m][cell], pressureSettingsChanged[m][cell], 0, "Pressure settings must not change temperature storage");

		var json = System.Text.Json.JsonSerializer.Serialize(spec, World.Params.WorldParams.JsonOptions);
		Program.True(!json.Contains("ContinentalityNoiseC") && !json.Contains("ContinentalityWavelengthKm")
			&& !json.Contains("ContinentalResponse") && !json.Contains("ContinentalityLengthKm"),
			"Removed settings must not be written into new profiles");
		spec.LandThermalTimeMonths = 2f;
		var world = new WorldSpec { Climate = spec };
		var worldJson = World.Params.WorldParams.ToJson(world, out var writeProblems);
		var restored = World.Params.WorldParams.ReadJson(worldJson, out var readProblems);
		Program.True(writeProblems.Count == 0 && readProblems.Count == 0 && restored != null
			&& restored.Climate.LandThermalTimeMonths == 2f, "Current thermal settings must round-trip through the formal world configuration codec");
	}

	static float[][] Solve(ClimateGrid grid, ClimateSpec spec)
	{
		var basis = new float[grid.Count];
		Array.Fill(basis, 15);
		var year = MonthlyInsolation.BuildYear(spec.Months, spec.ObliquityDeg);
		var output = new float[spec.Months][];
		for (int m = 0; m < output.Length; m++) output[m] = new float[grid.Count];
		MonthlyTemperatureModel.Compute(grid, spec, basis, year, output, CancellationToken.None);
		return output;
	}

	static double Range(float[][] monthly, int cell)
	{
		double low = double.PositiveInfinity, high = double.NegativeInfinity;
		foreach (var month in monthly) { low = Math.Min(low, month[cell]); high = Math.Max(high, month[cell]); }
		return high - low;
	}

	static ClimateGrid Grid()
	{
		var dirs = new Vector3[5];
		var neighbors = new int[5][];
		var land = new bool[5];
		for (int i = 0; i < 5; i++)
		{
			dirs[i] = new Vector3(MathF.Sqrt(0.5f), MathF.Sqrt(0.5f), 0);
			neighbors[i] = i == 0 ? new[] { 1 } : i == 4 ? new[] { 3 } : new[] { i - 1, i + 1 };
			land[i] = i > 0;
		}
		return ClimateGrid.FromArrays(dirs, neighbors, land, new float[5], neighborKm: 500);
	}
}
