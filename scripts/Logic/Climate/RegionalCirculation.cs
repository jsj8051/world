using System;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>沿用分区阶段的区域场。导入后第一次查询风或洋流时才重建。</summary>
internal static class RegionalCirculation
{
	internal static ICirculation Bind(AlgorithmChoice choice, ClimateGeography source, ClimateFacts climate)
	{
		var grid = source.Grid;
		var existing = source.Regional;
		existing?.Grid.ValidateTerrain(source.Terrain.Geometry);
		var regions = new Lazy<RegionalGeographyMap>(() => existing ?? RegionalGeography.Build(grid, default));
		return new CirculationQueries(choice, source, climate, regions);
	}
}

/// <summary>只使用背景风带和纬向洋流，不施加区域季风和海岸偏转。</summary>
internal static class ZonalCirculation
{
	internal static ICirculation Bind(AlgorithmChoice choice, ClimateGeography source, ClimateFacts climate)
		=> new CirculationQueries(choice, source, climate, null);
}

/// <summary>风层、月份和洋流独立延迟求值。区域方向场为可选输入。</summary>
internal sealed class CirculationQueries : ICirculation
{
	readonly Lazy<OceanCurrentModel> _ocean;
	public AlgorithmChoice Algorithm { get; }
	public CirculationSettings Settings { get; }
	public WindField Wind { get; }
	public OceanCurrentModel Ocean => _ocean.Value;
	public ClassifiedTerrain Terrain { get; }
	public ClimateFacts Climate { get; }

	internal CirculationQueries(AlgorithmChoice algorithm, ClimateGeography source, ClimateFacts climate,
		Lazy<RegionalGeographyMap> regions)
	{
		var grid = source.Grid;
		climate.ValidateTerrain(source.Terrain);
		grid.ValidateTerrain(source.Terrain.Geometry);
		Algorithm = algorithm;
		Terrain = source.Terrain;
		Climate = climate;
		Settings = climate.Circulation ?? throw new ArgumentException("气候/环流缺少自转和倾角设置");
		Wind = new WindField((kind, month) =>
			BuildWind(grid, regions?.Value, Terrain, Climate, Settings, kind, month));
		_ocean = new(() => RegionalGeography.SurfaceCurrents(grid, regions?.Value, Settings.Spin, default));
	}

	static WindFrame BuildWind(ClimateGrid grid, RegionalGeographyMap regions, ClassifiedTerrain terrain,
		ClimateFacts climate, CirculationSettings settings, WindKind kind, int month)
	{
		var vectors = new Vector3[grid.Count];
		var annualSpeed = month == 0 ? new float[grid.Count] : null;
		int startMonth = month == 0 ? 0 : month - 1;
		int endMonth = month == 0 ? WindField.MonthsPerYear : month;
		var seasons = new float[WindField.MonthsPerYear];
		for (int m = startMonth; m < endMonth; m++)
			seasons[m] = -MathF.Cos(m * MathF.PI / 6) * settings.Tilt / 23.44f;

		BackgroundParallelism.ForRanges(grid.Count, 2048, default, (start, end) =>
		{
			var landforms = terrain.Regions;
			for (int i = start; i < end; i++)
			{
				float latitude = grid.LatDeg(i);
				var background = new BackgroundWind(grid.Dirs[i], latitude, settings.Spin);
				float friction = grid.Land[i] ? 0.72f - 0.065f * (int)landforms[i].Elevation : 1;
				float contrast = climate[i].WetSeason == RainSeason.Monsoon ? 1.25f : 0.32f;
				if (month != 0)
				{
					vectors[i] = WindAt(seasons[month - 1]);
					continue;
				}

				// 季风反转时合成矢量可能接近零，年均风速仍按逐月模长求均值。
				var sum = Vector3.Zero;
				float speedSum = 0;
				foreach (float season in seasons)
				{
					var vector = WindAt(season);
					sum += vector;
					speedSum += vector.Length();
				}
				vectors[i] = sum / seasons.Length;
				annualSpeed[i] = speedSum / seasons.Length;

				Vector3 WindAt(float season)
				{
					var belt = background.AtSeason(season);
					var monsoon = (regions?[i].Inland ?? Vector3.Zero) * (contrast * season * Math.Clamp(latitude / 10, -1, 1));
					return Bounded(kind switch
					{
						WindKind.Surface => (belt * 0.8f + monsoon) * friction,
						WindKind.Low => belt + monsoon,
						WindKind.Free => belt * 1.25f + monsoon * 0.3f,
						_ => throw new ArgumentOutOfRangeException(nameof(kind)),
					});
				}
			}
		});
		return new WindFrame(ReadOnlyColumn.Own(vectors), annualSpeed == null ? null : ReadOnlyColumn.Own(annualSpeed));
	}

	static Vector3 Bounded(Vector3 value) => value.LengthSquared() > 1 ? value.Normalized() : value;
}
