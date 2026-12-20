using System;
using System.Collections.Generic;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>等纬球面实验网格；逐行固定陆格数，以精确控制陆地面积和纬度分布。</summary>
internal sealed class ControlledClimateGrid
{
	internal int Rows { get; }
	internal int Columns { get; }
	internal int StepDegrees { get; }
	internal int FirstLandRow => 40 / StepDegrees;
	internal int LandRows => 100 / StepDegrees;
	internal sealed record Layout(string Name, int PeriodDegrees, int LandDegrees, int TileDegrees);
	internal static readonly Layout[] Layouts =
	{
		new("one-continent", 360, 120, 100),
		new("several-continents", 90, 30, 50),
		new("small-islands", 12, 4, 4),
	};

	internal Vector3[] Directions { get; }
	internal int[][] Neighbors { get; }
	internal double[] CellAreaKm2 { get; }
	internal double NeighborKm { get; }
	internal float RadiusKm => SphericalFbmNoise.WorldRadiusKm;

	internal ControlledClimateGrid(int stepDegrees = 2)
	{
		if (stepDegrees is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(stepDegrees));
		StepDegrees = stepDegrees;
		Rows = 180 / stepDegrees;
		Columns = 360 / stepDegrees;
		Directions = new Vector3[Rows * Columns];
		Neighbors = new int[Rows * Columns][];
		CellAreaKm2 = new double[Rows * Columns];
		double step = StepDegrees * Math.PI / 180.0;
		for (int row = 0; row < Rows; row++)
		{
			float latitude = LatitudeDeg(row) * MathF.PI / 180f;
			double lower = (-90 + row * StepDegrees) * Math.PI / 180.0;
			double area = RadiusKm * (double)RadiusKm * step * (Math.Sin(lower + step) - Math.Sin(lower));
			for (int column = 0; column < Columns; column++)
			{
				int cell = row * Columns + column;
				float longitude = (-180 + (column + 0.5f) * StepDegrees) * MathF.PI / 180f;
				Directions[cell] = new Vector3(MathF.Cos(latitude) * MathF.Cos(longitude), MathF.Sin(latitude),
					MathF.Cos(latitude) * MathF.Sin(longitude));
				var adjacent = new List<int> { row * Columns + (column + Columns - 1) % Columns,
					row * Columns + (column + 1) % Columns };
				if (row > 0) adjacent.Add((row - 1) * Columns + column);
				if (row < Rows - 1) adjacent.Add((row + 1) * Columns + column);
				Neighbors[cell] = adjacent.ToArray();
				CellAreaKm2[cell] = area;
			}
		}
		double distance = 0; long edges = 0;
		for (int cell = 0; cell < Directions.Length; cell++)
		foreach (int neighbor in Neighbors[cell])
		{
			distance += RadiusKm * Math.Atan2(Directions[cell].Cross(Directions[neighbor]).Length(),
				Directions[cell].Dot(Directions[neighbor]));
			edges++;
		}
		NeighborKm = distance / edges;
	}

	internal float LatitudeDeg(int row) => -90 + (row + 0.5f) * StepDegrees;

	internal ClimateGrid Build(Layout layout, int longitudeShiftColumns = 0)
	{
		var land = new bool[Directions.Length];
		var height = new float[Directions.Length];
		int periodColumns = layout.PeriodDegrees / StepDegrees;
		int landColumns = layout.LandDegrees / StepDegrees;
		int tileRows = layout.TileDegrees / StepDegrees;
		for (int row = 0; row < Rows; row++)
		for (int column = 0; column < Columns; column++)
		{
			int cell = row * Columns + column;
			if (row >= FirstLandRow && row < FirstLandRow + LandRows)
			{
				int tile = (row - FirstLandRow) / tileRows;
				int phase = tile % 2 * (periodColumns / 2);
				int offset = (column - longitudeShiftColumns - phase + Columns * 2
					+ landColumns / 2) % periodColumns;
				land[cell] = offset < landColumns;
			}
			height[cell] = land[cell] ? 100f : -1000f;
		}
		return ClimateGrid.FromArrays(Directions, Neighbors, land, height, RadiusKm, NeighborKm);
	}

	internal double LandArea(ClimateGrid grid)
	{
		double area = 0;
		for (int cell = 0; cell < grid.Count; cell++) if (grid.Land[cell]) area += CellAreaKm2[cell];
		return area;
	}

	internal static int LandmassCount(ClimateGrid grid)
	{
		var visited = new bool[grid.Count];
		var queue = new Queue<int>();
		int count = 0;
		for (int start = 0; start < grid.Count; start++)
		{
			if (!grid.Land[start] || visited[start]) continue;
			count++; visited[start] = true; queue.Enqueue(start);
			while (queue.TryDequeue(out int cell))
			foreach (int neighbor in grid.Neighbors[cell])
			{
				if (visited[neighbor] || !grid.Land[neighbor]) continue;
				visited[neighbor] = true; queue.Enqueue(neighbor);
			}
		}
		return count;
	}
}
