using System;
using System.Collections.Generic;

namespace World.Data.Maps;

/// <summary>每格七个独立字节，柯本编号 0 表示水面。显式编解码，不依赖结构体内存布局。</summary>
internal sealed class EnvironmentSnapshot
{
	internal const int Columns = 7;
	public SnapshotArray<CellEnvironment> Cells { get; }
	public CirculationSettings Circulation { get; }

	internal EnvironmentSnapshot(IEnumerable<CellEnvironment> cells, CirculationSettings circulation)
	{
		Cells = new(cells);
		Circulation = circulation;
	}

	internal void Validate(TerrainSnapshot terrain, BasinsSnapshot basins, LakesSnapshot lakes, int n)
	{
		MapStructure.Length(Cells.Count, n, "environment/cells");
		MapStructure.Require(Circulation.Spin is >= -2 and <= 2 && Circulation.Tilt is >= -90 and <= 90,
			"environment/circulation", "Invalid rotation or tilt.");
		for (int i = 0; i < n; i++)
		{
			var c = Cells[i];
			int basin = basins.BasinId[i];
			int lake = basin < 0 ? -1 : lakes.LakeOfBasin[basin];
			bool flooded = lake >= 0 && terrain.HeightM[i] < lakes.SurfaceElevationM[lake];
			bool ocean = !terrain.FinalLand[i];
			MapStructure.Require(Enum.IsDefined(c.Terrain) && Enum.IsDefined(c.Elevation)
				&& Enum.IsDefined(c.Temperature) && Enum.IsDefined(c.Rainfall) && Enum.IsDefined(c.Seasons)
				&& Enum.IsDefined(c.WetSeason) && (c.Koppen == null || Enum.IsDefined(c.Koppen.Value)),
				"environment/cells", "Invalid environment grade or Köppen type.", index: i);
			MapStructure.Require((c.Terrain == Landform.Ocean) == ocean && (c.Elevation == ElevationLevel.Ocean) == ocean
				&& (c.Terrain == Landform.Lake) == flooded && c.Koppen.HasValue == !(ocean || flooded),
				"environment/cells", "Environment disagrees with shoreline or lake surface.", index: i);
		}
	}

	internal byte[] Encode()
	{
		var bytes = new byte[Cells.Count * Columns];
		for (int i = 0; i < Cells.Count; i++)
		{
			int p = i * Columns;
			var c = Cells[i];
			bytes[p] = (byte)c.Terrain;
			bytes[p + 1] = (byte)c.Elevation;
			bytes[p + 2] = (byte)c.Temperature;
			bytes[p + 3] = (byte)c.Rainfall;
			bytes[p + 4] = (byte)c.Seasons;
			bytes[p + 5] = (byte)c.WetSeason;
			bytes[p + 6] = (byte)c.Koppen.GetValueOrDefault();
		}
		return bytes;
	}

	internal static EnvironmentSnapshot Decode(SnapshotArray<byte> data, SnapshotArray<float> settings, int n)
	{
		MapStructure.Length(data.Count, n * Columns, "environment/cells");
		MapStructure.Length(settings.Count, 2, "environment/circulation");
		var cells = new SnapshotArray<CellEnvironment>(n, values =>
		{
			for (int i = 0; i < values.Length; i++)
			{
				int p = i * Columns;
				values[i] = new((Landform)data[p], (ElevationLevel)data[p + 1], (TemperatureLevel)data[p + 2],
					(RainfallLevel)data[p + 3], (ThermalSeason)data[p + 4], (RainSeason)data[p + 5],
					data[p + 6] == 0 ? null : (BiomeType)data[p + 6]);
			}
		});
		return new(cells, new(settings[0], settings[1]));
	}
}
