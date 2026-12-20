using System;
using System.Threading;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class TemperatureTransportTests
{
	internal static void MeridionalExchangeConservesBackgroundAndLocalRelief()
	{
		var spec = new ClimateSpec();
		var exchange = new MeridionalHeatTransport(spec);
		double sum = 0.0;
		for (int band = 0; band < 90; band++)
		{
			float latitude = (float)Math.Asin(-1.0 + (band + 0.5) * 2.0 / 90.0);
			sum += exchange.CorrectionC(latitude);
			Program.Near(exchange.CorrectionC(latitude), exchange.CorrectionC(-latitude), 1e-4, "Hemispheres must have symmetric exchange");
		}
		Program.Near(sum / 90, 0, 1e-5, "Equal-area background exchange must preserve its mean");
		Program.True(exchange.CorrectionC(0f) < 0f && exchange.CorrectionC(1.4f) > 0f, "Exchange must cool low latitudes and warm high latitudes");
		var grid = LineGrid(3, 100, 45);
		grid.HeightM[1] = 1000;
		var model = new TemperatureModel();
		model.Compute(grid, spec, new[] { 0f, 0f, 1f });
		Program.Near(model.AnnualC[0] - model.AnnualC[1], spec.LapseRateCPerKm, 1e-5, "Transport must not smear lapse cooling");
		Program.Near(model.AnnualC[2] - model.AnnualC[0], spec.OceanCurrentWarmthC, 1e-5, "Transport must not smear ocean anomalies");
		spec.MeridionalHeatDiffusivity = 0;
		Program.Near(new MeridionalHeatTransport(spec).CorrectionC(0.6f), 0, 1e-6, "Zero diffusivity must disable exchange");
	}

	internal static void CoastalWarmthUsesDistanceAndNotCellOrder()
	{
		var coarse = LineGrid(26, 100, 45);
		var fine = LineGrid(51, 50, 45);
		float[] Coasts(ClimateGrid grid)
		{
			var warmth = new float[grid.Count];
			var strength = new float[grid.Count];
			warmth[0] = strength[0] = 1;
			return OceanCurrentModel.FromSaved(new Vector3[grid.Count], warmth, strength).BuildCoastalWarmth(grid);
		}
		var a = Coasts(coarse);
		var b = Coasts(fine);
		Program.Near(a[0], 1, 0, "Ocean source must remain unchanged");
		Program.True(a[1] > a[5] && a[5] > a[10] && a[10] > a[15] && a[15] > a[19], "Ocean influence must decay inland beyond the coastal cell");
		Program.Near(a[10], Math.Exp(-2), 1e-6, "1000 km must use the 500 km decay length");
		Program.Near(a[10], b[20], 1e-6, "Same distance must not depend on grid resolution");
		Program.Near(a[20], 0, 0, "Influence must stop at 2000 km");

		int n = coarse.Count;
		var dirs = new Vector3[n];
		var neighbors = new int[n][];
		var land = new bool[n];
		var source = new float[n];
		var strengths = new float[n];
		for (int i = 0; i < n; i++)
		{
			int reversed = n - 1 - i;
			dirs[reversed] = coarse.Dirs[i];
			land[reversed] = coarse.Land[i];
			neighbors[reversed] = Array.ConvertAll(coarse.Neighbors[i], cell => n - 1 - cell);
		}
		source[n - 1] = strengths[n - 1] = 1;
		var reversedGrid = ClimateGrid.FromArrays(dirs, neighbors, land, new float[n], neighborKm: 100);
		var reversedWarmth = OceanCurrentModel.FromSaved(new Vector3[n], source, strengths).BuildCoastalWarmth(reversedGrid);
		for (int i = 0; i < n; i++) Program.Near(a[i], reversedWarmth[n - 1 - i], 1e-6, "Cell numbering must not affect propagation");

		var mixed = LineGrid(3, 100, 45);
		mixed.Land[2] = false;
		mixed = ClimateGrid.FromArrays(mixed.Dirs, mixed.Neighbors, mixed.Land, mixed.HeightM, neighborKm: 100);
		var cancellation = OceanCurrentModel.FromSaved(new Vector3[3], new[] { 1f, 0f, -1f }, new[] { 1f, 0f, 1f }).BuildCoastalWarmth(mixed);
		Program.Near(cancellation[1], 0, 1e-6, "Equal warm and cold coasts must cancel");
		Array.Fill(land, true);
		var allLand = ClimateGrid.FromArrays(dirs, neighbors, land, new float[n], neighborKm: 100);
		var noOcean = OceanCurrentModel.FromSaved(new Vector3[n], source, strengths).BuildCoastalWarmth(allLand);
		foreach (float value in noOcean) Program.Near(value, 0, 0, "All-land worlds have no ocean source");
	}

	internal static void StellarMultiplierScalesSeasonsWithoutDoubleMeanHeating()
	{
		var grid = LineGrid(1, 100, 45);
		var spec = new ClimateSpec { AlbedoCoolingC = 0 };
		var insolation = MonthlyInsolation.BuildYear(12, spec.ObliquityDeg);
		var reference = Monthly(grid, spec, new[] { 15f }, insolation);
		spec.Insolation = 1.5f;
		var brighter = Monthly(grid, spec, new[] { 15f }, insolation);
		double mean = 0;
		for (int month = 0; month < 12; month++)
		{
			Program.Near(brighter[month][0] - 15, 1.5 * (reference[month][0] - 15), 1e-5, "Stellar multiplier must scale seasonal forcing");
			mean += brighter[month][0] / 12.0;
		}
		Program.Near(mean, 15, 1e-5, "Monthly anomalies must not add a second annual heating term");
		var model = new TemperatureModel();
		float previous = float.NegativeInfinity;
		foreach (float multiplier in new[] { 0.9f, 0.999f, 1f, 1.001f, 1.1f })
		{
			spec.Insolation = multiplier;
			model.Compute(grid, spec, null);
			Program.True(model.AnnualC[0] > previous, "Annual background must increase continuously with stellar forcing");
			previous = model.AnnualC[0];
		}
		spec.AlbedoCoolingC = 10;
		previous = float.NegativeInfinity;
		foreach (float multiplier in new[] { 0.9f, 1f, 1.1f })
		{
			spec.Insolation = multiplier;
			model.Compute(grid, spec, null);
			var months = Monthly(grid, spec, model.AnnualC, insolation);
			double annual = 0;
			foreach (var month in months) annual += month[0] / 12.0;
			Program.True(annual > previous, "Final annual temperature must increase under stronger stellar forcing");
			previous = (float)annual;
		}
		spec.Insolation = 0;
		foreach (var month in Monthly(grid, spec, new[] { 15f }, insolation))
			Program.Near(month[0], 15, 1e-5, "Zero incoming radiation must remove seasonal forcing");
	}

	static float[][] Monthly(ClimateGrid grid, ClimateSpec spec, float[] basis, MonthlyInsolation[] insolation)
	{
		var result = new float[insolation.Length][];
		for (int m = 0; m < result.Length; m++) result[m] = new float[grid.Count];
		MonthlyTemperatureModel.Compute(grid, spec, basis, insolation, result, CancellationToken.None);
		return result;
	}

	static ClimateGrid LineGrid(int count, double neighborKm, float latitudeDeg)
	{
		var dirs = new Vector3[count];
		var neighbors = new int[count][];
		var land = new bool[count];
		float latitude = latitudeDeg * MathF.PI / 180;
		for (int i = 0; i < count; i++)
		{
			dirs[i] = new Vector3(MathF.Cos(latitude), MathF.Sin(latitude), 0);
			neighbors[i] = count == 1 ? Array.Empty<int>() : i == 0 ? new[] { 1 } : i == count - 1 ? new[] { i - 1 } : new[] { i - 1, i + 1 };
			land[i] = i > 0;
		}
		return ClimateGrid.FromArrays(dirs, neighbors, land, new float[count], neighborKm: neighborKm);
	}
}
