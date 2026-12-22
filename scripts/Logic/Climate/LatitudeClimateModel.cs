using System;
using System.Threading;
using World.Data;
using World.Utils;

namespace World.Logic;

internal sealed record LatitudeClimateInputs(AlgorithmChoice Algorithm, int Seed, CirculationSettings Circulation,
	float TemperatureOffset, float RainfallOffset, float SeasonalContrast) : ClimateInputs(Algorithm, Seed, Circulation);

/// <summary>纬向气候带。纬度与海拔控制冷暖，海岸距离控制内陆干燥和季节性，不使用区域噪声。</summary>
internal static class LatitudeClimateModel
{
	internal static CalculateClimate Bind(AlgorithmChoice algorithm, ClimateSpec spec, int seed)
	{
		if (spec == null || !float.IsFinite(spec.ObliquityDeg) || !float.IsFinite(spec.RotationSpeed)
			|| !float.IsFinite(spec.TemperatureOffset) || !float.IsFinite(spec.RainfallOffset)
			|| !float.IsFinite(spec.SeasonalContrast))
			throw new ArgumentException("气候/纬向分区缺少有限的行星或等级参数");
		var inputs = new LatitudeClimateInputs(algorithm, seed, CirculationSettings.From(spec),
			spec.TemperatureOffset, spec.RainfallOffset, spec.SeasonalContrast);
		return (source, token) => Calculate(source, inputs, token);
	}

	static ClimateFacts Calculate(ClimateGeography source, LatitudeClimateInputs spec, CancellationToken token)
	{
		var terrain = source.Terrain;
		var grid = source.Grid;
		var cells = new CellClimate[grid.Count];
		BackgroundParallelism.ForRanges(grid.Count, 1024, token, (start, end) =>
		{
			for (int i = start; i < end; i++)
			{
				float latitude = Math.Abs(grid.LatDeg(i));
				int hops = terrain.Geometry.FinalDistToCoast[i];
				float inland = !grid.Land[i] ? 0 : hops < 0 ? 1 : 1 - MathF.Exp(-(float)(hops * grid.NeighborKm / 1200));
				float elevation = Math.Max(0, terrain.Geometry.HeightM[i] - terrain.Geometry.SeaLevelM);
				float heat = 5.6f - 6 * MathF.Pow(latitude / 90, 1.55f) - elevation / 1200 + spec.TemperatureOffset;
				float equator = 1 - MathOps.Smoothstep(4, 22, latitude);
				float dryBelt = 1 - MathOps.Smoothstep(0, 18, Math.Abs(latitude - 30));
				float rain = 4.5f + 1.6f * equator - 2.6f * dryBelt - inland * 2
					- 3 * MathOps.Smoothstep(55, 85, latitude) + spec.RainfallOffset;
				float contrast = spec.SeasonalContrast * Math.Abs(spec.Circulation.Tilt) / 23.44f
					* MathOps.Smoothstep(5, 45, latitude) * (1 + inland);
				var seasons = contrast < 0.5f ? ThermalSeason.Stable
					: contrast < 1.5f ? ThermalSeason.Seasonal : ThermalSeason.Continental;
				var wet = latitude is > 8 and < 24 ? RainSeason.SummerWet
					: latitude is >= 30 and < 43 && inland < 0.45f ? RainSeason.WinterWet : RainSeason.Even;
				cells[i] = new((TemperatureLevel)ClimateGrades.Clamp((int)MathF.Round(heat)),
					(RainfallLevel)ClimateGrades.Clamp((int)MathF.Round(rain)), seasons, wet);
			}
		});
		return new ClimateFacts(terrain, cells, spec);
	}
}
