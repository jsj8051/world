using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class PrecipitationReplay
{
	internal static float[][] ComputeFromWind(ClimateGrid grid, ClimateSpec spec, float[] coastalWarmth,
		int seed, Vector3[][] monthlyLowWind)
	{
		var model = new MonthlyPrecipitationModel(grid, spec, coastalWarmth, seed);
		var year = MonthlyInsolation.BuildYear(monthlyLowWind.Length, spec.ObliquityDeg);
		var monthly = new float[monthlyLowWind.Length][];
		for (int month = 0; month < monthly.Length; month++)
		{
			monthly[month] = new float[grid.Count];
			model.BuildMonth(year[month].DeclinationRad, monthlyLowWind[month], monthly[month]);
		}
		return monthly;
	}
}
