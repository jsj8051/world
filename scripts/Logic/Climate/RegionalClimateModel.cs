using System;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

internal sealed record RegionalClimateInputs(AlgorithmChoice Algorithm, int Seed, CirculationSettings Circulation,
	bool Prograde, float ObliquityDeg, float TemperatureOffset, float RainfallOffset, float SeasonalContrast,
	float MonsoonStrength, float RegionalScaleKm, float RainShadowStrength) : ClimateInputs(Algorithm, Seed, Circulation);

/// <summary>从地貌和区域海陆格局直接选取气候等级。分区时只使用无量纲的相对冷暖、干湿和季节强度。</summary>
internal static class RegionalClimateModel
{
	internal static CalculateClimate Bind(AlgorithmChoice algorithm, ClimateSpec spec, int seed)
	{
		if (spec == null) throw new ArgumentException("气候/区域分区缺少气候参数");
		if (!float.IsFinite(spec.RotationSpeed) || !float.IsFinite(spec.ObliquityDeg)
			|| !float.IsFinite(spec.TemperatureOffset) || !float.IsFinite(spec.RainfallOffset)
			|| !float.IsFinite(spec.SeasonalContrast) || !float.IsFinite(spec.MonsoonStrength)
			|| !float.IsFinite(spec.RegionalScaleKm) || !float.IsFinite(spec.RainShadowStrength))
			throw new ArgumentException("气候/区域分区的行星和气候参数必须为有限值");
		var inputs = new RegionalClimateInputs(algorithm, seed, CirculationSettings.From(spec), spec.Prograde,
			spec.ObliquityDeg, spec.TemperatureOffset, spec.RainfallOffset, spec.SeasonalContrast,
			spec.MonsoonStrength, spec.RegionalScaleKm, spec.RainShadowStrength);
		return (source, token) => Calculate(source.Terrain, source.RequireRegional(token), inputs, token);
	}

	static ClimateFacts Calculate(ClassifiedTerrain terrain, RegionalGeographyMap geography,
		RegionalClimateInputs spec, CancellationToken token)
	{
		terrain.RequireGenerationInput();
		var grid = geography.Grid;
		grid.ValidateTerrain(terrain.Geometry);
		var settings = spec.Circulation;
		var weather = new SphericalFbmNoise(SeedDerivation.Derive(spec.Seed, SeedDerivation.Climate_Regional), Math.Max(1, spec.RegionalScaleKm), 2);
		var cells = new CellClimate[grid.Count];
		BackgroundParallelism.ForRanges(grid.Count, 1024, token, (start, end) =>
		{
			var regions = terrain.Regions;
			for (int i = start; i < end; i++)
			{
				var r = grid.Dirs[i];
				float latitudeDeg = grid.LatDeg(i);
				var background = new BackgroundWind(r, latitudeDeg, settings.Spin);
				float facing = geography[i].Inland.Dot(background.East) * (spec.Prograde ? 1 : -1);
				float noise = weather.Sample(r);
				float inland = grid.Land[i] ? 0.55f * geography[i].LandFraction
					+ 0.45f * (1 - MathF.Exp(-(float)(grid.NeighborKm * Math.Max(0, terrain.Geometry.FinalDistToCoast[i])) / 860)) : 0;
				// 扰动纬度只控制区域气候分布，迎背风沿真实纬度上的背景风计算。
				float latitude = Math.Max(0, Math.Abs(latitudeDeg) + noise * 9);
				var region = regions[i];
				var seasons = Seasonality(spec, latitude, inland);
				float monsoon = MonsoonInfluence(spec, latitude, facing, geography[i].Inland.Length());
				float westerlies = MathOps.Smoothstep(26, 44, latitude) * (1 - MathOps.Smoothstep(57, 70, latitude));
				float exposure = SlopeExposure(grid.Ball, regions, i, background.ForRainShadow());
				float moisture = Moisture(spec, latitude, inland, facing, noise, monsoon, westerlies, exposure);
				var rain = (RainfallLevel)Grade(moisture);
				var temperature = Temperature(spec, latitude, inland, facing, region.Elevation, moisture);
				var wet = RainPattern(spec.ObliquityDeg, latitude, facing, inland, monsoon, rain);
				cells[i] = new(temperature, rain, seasons, wet);
			}
		});
		return new ClimateFacts(terrain, cells, spec);
	}

	static int Grade(float value) => ClimateGrades.Clamp((int)MathF.Round(value));

	static ThermalSeason Seasonality(RegionalClimateInputs spec, float latitude, float inland)
	{
		float seasonality = MathOps.Smoothstep(5, 45, latitude) * (0.9f + inland * 1.5f)
			* spec.SeasonalContrast * (spec.ObliquityDeg / 23.44f);
		return seasonality < 0.41f || latitude > 76 ? ThermalSeason.Stable
			: seasonality < 1.65f ? ThermalSeason.Seasonal : ThermalSeason.Continental;
	}

	static TemperatureLevel Temperature(RegionalClimateInputs spec, float latitude, float inland, float facing,
		ElevationLevel elevation, float moisture)
	{
		float relief = Math.Max(0, (int)elevation - 1);
		float heat = 5.38f - latitude * latitude / 1020f - relief * relief * 0.159f
			+ spec.TemperatureOffset - 0.42f * facing - 0.35f * inland;
		return (TemperatureLevel)Grade(heat + 0.35f * Math.Max(0, 3 - moisture));
	}

	static float MonsoonInfluence(RegionalClimateInputs spec, float latitude, float facing, float gradient)
	{
		return Math.Max(0, -facing + 0.55f * gradient)
			* MathOps.Smoothstep(3, 12, latitude) * (1 - MathOps.Smoothstep(31, 51, latitude))
			* 1.2f * spec.MonsoonStrength * (spec.ObliquityDeg / 23.44f);
	}

	static float Moisture(RegionalClimateInputs spec, float latitude, float inland, float facing, float noise,
		float monsoon, float westerlies, float shadow)
	{
		float tropics = 1 - MathOps.Smoothstep(5, 23, latitude);
		float subtropics = MathOps.Smoothstep(12, 25, latitude) * (1 - MathOps.Smoothstep(29, 45, latitude));
		float onshore = facing * (2 * westerlies - 1);
		return 4.1f + 2.35f * tropics
			- 2.125f * subtropics - 1.85f * inland
			+ 0.75f * westerlies + onshore + 1.55f * monsoon + shadow * spec.RainShadowStrength
			- 2 * MathOps.Smoothstep(53, 84, latitude) + noise * 1.68f
			+ spec.RainfallOffset;
	}

	static RainSeason RainPattern(float tilt, float latitude, float facing, float inland, float monsoon, RainfallLevel rain)
	{
		if (tilt <= 0) return RainSeason.Even;
		return monsoon > 0.62f && rain >= RainfallLevel.Moderate ? RainSeason.Monsoon
			: latitude is > 28 and < 46 && facing > 0.16f ? RainSeason.WinterWet
			: latitude is > 6 and < 25 || inland > 0.78f && latitude < 55 ? RainSeason.SummerWet : RainSeason.Even;
	}

	// 比较主风轴两侧的相对地势，迎风坡增湿、背风坡减湿。
	static float SlopeExposure(Ball ball, ReadOnlySpan<TerrainRegion> regions, int i, Vector3 wind)
	{
		float exposure = 0;
		foreach (int j in ball.CellNeighbors[i])
		{
			if (regions[j].Form == Landform.Ocean) continue;
			float along = wind.Dot((ball.CellDirs[j] - ball.CellDirs[i]).Normalized());
			exposure += along * ((int)regions[j].Elevation - (int)regions[i].Elevation);
		}
		return Math.Clamp(exposure * 0.55f, -2, 2);
	}
}
