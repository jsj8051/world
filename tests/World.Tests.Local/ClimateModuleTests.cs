using System;
using System.Threading.Tasks;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class ClimateModuleTests
{
	internal static void SharedRainModelUsesIndependentMonthBuffers()
	{
		var grid = Grid();
		var spec = new ClimateSpec();
		var model = new MonthlyPrecipitationModel(grid, spec, null, 42);
		var year = MonthlyInsolation.BuildYear(12, spec.ObliquityDeg);
		var wind = new Vector3[grid.Count];
		for (int i = 0; i < wind.Length; i++) wind[i] = Vector3.Forward * 0.5f;
		var sequential = new float[12][];
		var parallel = new float[12][];
		for (int month = 0; month < 12; month++)
		{
			sequential[month] = new float[grid.Count];
			model.BuildMonth(year[month].DeclinationRad, wind, sequential[month]);
		}
		Parallel.For(0, 12, month =>
		{
			parallel[month] = new float[grid.Count];
			model.BuildMonth(year[month].DeclinationRad, wind, parallel[month]);
		});
		for (int month = 0; month < 12; month++)
			for (int cell = 0; cell < grid.Count; cell++)
				Program.True(BitConverter.SingleToInt32Bits(sequential[month][cell]) == BitConverter.SingleToInt32Bits(parallel[month][cell]), "Shared precipitation inputs must not be mutated by concurrent months");
	}

	internal static void AnnualSummariesPreserveTiesAndScalarWindSpeed()
	{
		var rain = new[] { new[] { 100f, 100f, 100f }, new[] { 100f, 100f, 100f } };
		var annual = new float[3];
		var dry = new float[3];
		var index = new int[3];
		PrecipitationAnnualSummary.Compute(rain, annual, dry, index);
		Program.True(index[0] == 0 && index[1] == 0 && index[2] == 0, "Dry-month ties must retain the first month");
		var winds = new[] { new[] { Vector3.Right }, new[] { -Vector3.Right } };
		var summary = WindAnnualSummary.Create(winds, winds, winds);
		Program.Near(summary.Surface.Annual[0].Length(), 0, 0, "Opposite winds cancel in the vector mean");
		Program.Near(summary.Surface.AnnualSpeed[0], 1, 0, "Scalar mean speed must not cancel");
	}

	static ClimateGrid Grid() => ClimateGrid.FromArrays(
		new[] { Vector3.Right, new Vector3(0.98f, 0, 0.2f).Normalized(), new Vector3(0.92f, 0, 0.4f).Normalized() },
		new[] { new[] { 1 }, new[] { 0, 2 }, new[] { 1 } },
		new[] { false, true, true }, new[] { -100f, 100f, 200f }, neighborKm: 100);
}
