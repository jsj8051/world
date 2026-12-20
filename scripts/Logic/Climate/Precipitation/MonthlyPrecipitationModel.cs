using System;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>月降水模型；构造后只读共享输入，每次调用的输出与工作缓冲由调用方独立持有。</summary>
internal sealed class MonthlyPrecipitationModel
{
	readonly record struct RainBands(float Latitude, float PolarFront, float Subtropical);

	readonly ClimateGrid _grid;
	readonly ClimateSpec _spec;
	readonly float[] _coastalWarmth;
	readonly Vector3[] _elevationGradient;
	readonly float[] _noise;
	readonly RainBands[] _rainBands;

	internal MonthlyPrecipitationModel(ClimateGrid grid, ClimateSpec spec, float[] coastalWarmth, int seed)
	{
		_grid = grid;
		_spec = spec;
		_coastalWarmth = coastalWarmth;
		_elevationGradient = BuildElevationGradient(grid);
		var precipNoise = new SphericalFbmNoise(seed ^ 0x4D5E6F, spec.PrecipNoiseWavelengthKm, 4);
		_noise = new float[grid.Count];
		for (int i = 0; i < grid.Count; i++) _noise[i] = precipNoise.Sample(grid.Dirs[i]);
		_rainBands = BuildRainBands(grid, spec);
	}

	internal void BuildMonth(float deltaRad, Vector3[] windMonth, float[] destination)
	{
		float deltaDeg = deltaRad * 180f / MathF.PI;

		for (int i = 0; i < _grid.Count; i++)
		{
			float p = MonthPrecipBase(_grid, _spec, i, _rainBands[i], deltaDeg, _noise, _coastalWarmth);

			var wind = windMonth[i];
			if (wind.LengthSquared() > 1e-9f)
			{
				float upslope = wind.Normalized().Dot(_elevationGradient[i]);
				p *= 1f + Math.Clamp(upslope * _spec.OrographicGain, -0.65f, 0.65f);
			}

			destination[i] = MathF.Max(0f, p);
		}
	}

	static RainBands[] BuildRainBands(ClimateGrid grid, ClimateSpec spec)
	{
		float subCenter = 26f + (spec.ObliquityDeg - 23.4f) * 0.12f;
		var bands = new RainBands[grid.Count];
		for (int i = 0; i < bands.Length; i++)
		{
			float latitude = grid.LatDeg(i);
			float latAbs = MathF.Abs(latitude);
			float polarFront = spec.PrecipPolarFrontMmPerMonth * MathF.Exp(-(latAbs - 62f) * (latAbs - 62f) / (2f * 14f * 14f));
			float subtropical = 1f - spec.PrecipSubtropicalSuppression
				* MathF.Exp(-(latAbs - subCenter) * (latAbs - subCenter) / (2f * 9f * 9f));
			bands[i] = new RainBands(latitude, polarFront, subtropical);
		}
		return bands;
	}

	static float MonthPrecipBase(ClimateGrid grid, ClimateSpec spec, int i, RainBands bands, float deltaDeg,
		float[] noise, float[] coastalWarmth)
	{
		// ITCZ 必须用带符号纬度配带符号偏移：取绝对值会把摆动截断到正半轴，南半球雨季永久消失。
		float itczOffset = bands.Latitude - deltaDeg;
		float itcz = spec.PrecipItczMmPerMonth * MathF.Exp(-itczOffset * itczOffset / (2f * 12f * 12f));

		float p = (spec.PrecipBaseMmPerMonth + itcz + bands.PolarFront) * bands.Subtropical;
		p *= 1f + (spec.Insolation - 1f) * 0.30f;
		p *= 1f + noise[i] * spec.PrecipNoiseAmount;

		if (coastalWarmth != null) p *= 1f + coastalWarmth[i] * 0.25f;

		// 地形抬升：海拔越高越容易成雨（与风向无关的“高度基线”，风向雨影另算）。
		if (grid.Land[i] && grid.ElevNorm[i] > 0f)
			p *= 1f + MathF.Min(grid.ElevNorm[i], 1f) * 0.4f;

		return p;
	}

	static Vector3[] BuildElevationGradient(ClimateGrid grid)
	{
		int n = grid.Count;
		var gradient = new Vector3[n];
		for (int i = 0; i < n; i++)
		{
			var sum = Vector3.Zero;
			foreach (int nb in grid.Neighbors[i])
			{
				var edge = grid.Dirs[nb] - grid.Dirs[i];
				float len = edge.Length();
				if (len < 1e-9f) continue;
				sum += (grid.ElevNorm[nb] - grid.ElevNorm[i]) * (edge / len);
			}
			gradient[i] = sum;
		}
		return gradient;
	}
}
