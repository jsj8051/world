using System;
using System.Threading;
using World.Data;

namespace World.Logic;

/// <summary>用月中日平均辐照与海陆热惯性求解周期性的逐月温度。</summary>
internal static class MonthlyTemperatureModel
{
	const double ReferenceInsolationAnomaly = 0.20;

	public static void Compute(ClimateGrid grid, ClimateSpec spec, float[] baseTempC,
		MonthlyInsolation[] insolation, float[][] temperatureC, CancellationToken cancellation)
	{
		int monthCount = insolation.Length;
		double monthLength = 12.0 / monthCount;
		double sensitivity = spec.SeasonalBaseC / ReferenceInsolationAnomaly;
		var dailyMean = new double[monthCount];
		var oceanState = new double[monthCount];
		var surfaceInput = new double[monthCount];
		double oceanRate = 1.0 / ThermalTimeMonths(spec.OceanThermalTimeMonths, 4.0);

		for (int cell = 0; cell < grid.Count; cell++)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();

			double latitude = grid.LatRad(cell);
			double sinLatitude = Math.Sin(latitude);
			double cosLatitude = Math.Max(0.0, Math.Cos(latitude));
			double annualMean = 0.0;
			for (int month = 0; month < monthCount; month++)
			{
				dailyMean[month] = Math.Max(0.0, spec.Insolation) * insolation[month].DailyMean(sinLatitude, cosLatitude);
				annualMean += dailyMean[month];
			}
			annualMean /= monthCount;

			double oceanRetention = Math.Exp(-monthLength * oceanRate);
			double ocean = PeriodicStart(dailyMean, oceanRetention);
			for (int month = 0; month < monthCount; month++)
			{
				ocean = oceanRetention * ocean + (1.0 - oceanRetention) * dailyMean[month];
				oceanState[month] = ocean;
			}

			double surfaceRate = grid.Land[cell] ? 1.0 / ThermalTimeMonths(spec.LandThermalTimeMonths, 1.0) : oceanRate;
			double exchangeRate = CoastalExchangeRate(grid, spec, cell);
			double totalRate = surfaceRate + exchangeRate;
			double retention = Math.Exp(-monthLength * totalRate);
			// dS/dt = surfaceRate*(Q-S) + exchangeRate*(Ocean-S); exchange does not change land heat capacity.
			for (int month = 0; month < monthCount; month++)
				surfaceInput[month] = (surfaceRate * dailyMean[month] + exchangeRate * oceanState[month]) / totalRate;
			double retainedInsolation = PeriodicStart(surfaceInput, retention);

			float groundAlbedo = grid.Land[cell] ? spec.AlbedoLand : spec.AlbedoOcean;
			if (grid.ElevNorm[cell] > spec.AlpineElevNorm) groundAlbedo = spec.AlbedoSnow;
			double groundCooling = groundAlbedo * spec.AlbedoCoolingC;
			double iceCooling = (spec.AlbedoIceCap - groundAlbedo) * spec.AlbedoCoolingC;

			for (int month = 0; month < monthCount; month++)
			{
				retainedInsolation = retention * retainedInsolation + (1.0 - retention) * surfaceInput[month];
				double temperature = baseTempC[cell] + sensitivity * (retainedInsolation - annualMean)
					- groundCooling * retainedInsolation;
				double ice = IceFraction(temperature, spec.IceMeltC, spec.IceFullC);
				temperatureC[month][cell] = (float)(temperature - ice * iceCooling * dailyMean[month]);
			}
		}
	}

	static double ThermalTimeMonths(float value, double fallback) =>
		float.IsFinite(value) ? Math.Clamp((double)value, 0.01, 1200.0) : fallback;

	static double PeriodicStart(double[] input, double retention)
	{
		double state = 0.0;
		foreach (double forcing in input) state = retention * state + (1.0 - retention) * forcing;
		// Enforce the same state at both ends of the year without multi-year warm-up.
		return state / (1.0 - Math.Pow(retention, input.Length));
	}

	static double CoastalExchangeRate(ClimateGrid grid, ClimateSpec spec, int cell)
	{
		if (!grid.Land[cell] || grid.DistToCoast[cell] <= 0
			|| !float.IsFinite(spec.CoastalHeatExchangeLengthKm) || spec.CoastalHeatExchangeLengthKm <= 0f
			|| !float.IsFinite(spec.CoastalHeatExchangePerMonth)) return 0.0;
		double distanceKm = Math.Max(0, grid.DistToCoast[cell] - 1) * grid.NeighborKm;
		return Math.Clamp((double)spec.CoastalHeatExchangePerMonth, 0.0, 100.0) * Math.Exp(-distanceKm / spec.CoastalHeatExchangeLengthKm);
	}

	/// <summary>冰比例在融冰温度与完全结冰温度之间平滑过渡。</summary>
	static double IceFraction(double temperatureC, float meltC, float fullC)
	{
		if (meltC <= fullC) return temperatureC <= fullC ? 1.0 : 0.0;
		double x = Math.Clamp((meltC - temperatureC) / (meltC - fullC), 0.0, 1.0);
		return x * x * (3.0 - 2.0 * x);
	}
}
