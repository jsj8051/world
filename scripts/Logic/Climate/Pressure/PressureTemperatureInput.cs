using World.Data;

namespace World.Logic;

internal static class PressureTemperatureInput
{
	internal static void BuildMonth(ClimateGrid grid, ClimateSpec spec, float[] surfaceC, float[] seaLevelC)
	{
		for (int cell = 0; cell < grid.Count; cell++)
			seaLevelC[cell] = SeaLevelEquivalent(surfaceC[cell], grid, spec, cell);
	}

	static float SeaLevelEquivalent(float temperatureC, ClimateGrid grid, ClimateSpec spec, int cell) =>
		temperatureC + (grid.Land[cell] && grid.HeightM[cell] > 0f ? spec.LapseRateCPerKm / 1000f * grid.HeightM[cell] : 0f);
}
