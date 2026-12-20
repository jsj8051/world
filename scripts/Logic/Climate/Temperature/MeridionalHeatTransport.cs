using System;
using World.Data;

namespace World.Logic;

/// <summary>Equal-area zonal background heat exchange; local terrain and ocean anomalies are not mixed.</summary>
internal sealed class MeridionalHeatTransport
{
	const int BandCount = 90;
	readonly double[] _correction = new double[BandCount];

	internal MeridionalHeatTransport(ClimateSpec spec)
	{
		double spacing = 2.0 / BandCount;
		double diffusivity = Math.Max(0.0, spec.MeridionalHeatDiffusivity);
		var diagonal = new double[BandCount];
		var upper = new double[BandCount];
		var right = new double[BandCount];
		var original = new double[BandCount];
		for (int band = 0; band < BandCount; band++)
		{
			double south = -1.0 + band * spacing;
			double north = south + spacing;
			double lowerWeight = band == 0 ? 0.0 : diffusivity * (1.0 - south * south) / (spacing * spacing);
			double upperWeight = band == BandCount - 1 ? 0.0 : diffusivity * (1.0 - north * north) / (spacing * spacing);
			diagonal[band] = 1.0 + lowerWeight + upperWeight;
			upper[band] = -upperWeight;
			original[band] = TemperatureModel.BackgroundC((float)Math.Asin((south + north) * 0.5), spec);
			right[band] = original[band];
			if (band == 0) continue;
			double factor = -lowerWeight / diagonal[band - 1];
			diagonal[band] -= factor * upper[band - 1];
			right[band] -= factor * right[band - 1];
		}
		// No-flux poles and symmetric face exchange preserve the equal-area background mean.
		for (int band = BandCount - 1; band >= 0; band--)
		{
			double next = band + 1 < BandCount ? right[band + 1] : 0.0;
			right[band] = (right[band] - upper[band] * next) / diagonal[band];
			_correction[band] = right[band] - original[band];
		}
	}

	internal float CorrectionC(float latitudeRad)
	{
		double coordinate = Math.Clamp((Math.Sin(latitudeRad) + 1.0) * 0.5 * BandCount - 0.5, 0.0, BandCount - 1.0);
		int lower = (int)coordinate;
		int upper = Math.Min(lower + 1, BandCount - 1);
		return (float)(_correction[lower] + (coordinate - lower) * (_correction[upper] - _correction[lower]));
	}
}
