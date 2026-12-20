using System;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>按初始面积给示踪点加权，同时保留原地观测。跨板后仍跟着所在格走，单独记录换板比例。</summary>
internal sealed class PlateSubsidenceAudit
{
	readonly Ball _ball;
	readonly EvolutionSpec _spec;
	readonly SculptingSurfaceState _initial;
	readonly double[] _areas;
	readonly int[] _origins;
	readonly Vector3[] _positions;
	readonly int[] _cells;
	readonly bool[] _changedPlate;
	readonly double _totalArea;

	internal PlateSubsidenceAudit(Ball ball, EvolutionSpec spec, SculptingSurfaceState initial, double[] areas,
		int plateId, int minimumBoundaryHops)
	{
		_ball = ball;
		_spec = spec;
		_initial = initial;
		_areas = areas;
		ArgumentOutOfRangeException.ThrowIfNegative(minimumBoundaryHops);
		// 以初始板界格为第 0 圈。只用于同一分辨率内的分区对照。
		var distance = minimumBoundaryHops == 0 ? null : LandMaskOps.HopsFrom(ball, i =>
			initial.PlateOfCell[i] == plateId && ball.CellNeighbors[i].Any(j => initial.PlateOfCell[j] != plateId));
		_origins = Enumerable.Range(0, initial.CellCount).Where(i =>
			initial.PlateOfCell[i] == plateId && initial.HeightM[i] > initial.SeaLevelM
			&& (distance == null || distance[i] < 0 || distance[i] >= minimumBoundaryHops)).ToArray();
		if (_origins.Length == 0) throw new ArgumentException("指定范围没有初始陆地", nameof(plateId));
		_totalArea = _origins.Sum(i => areas[i]);
		_positions = _origins.Select(i => ball.CellDirs[i]).ToArray();
		_cells = _origins.ToArray();
		_changedPlate = new bool[_cells.Length];
	}

	internal void Advance(PlateMovementResult motion, SculptingSurfaceState surface)
	{
		var sampler = new SculptingMotionSampler(_ball, motion);
		for (int i = 0; i < _cells.Length; i++)
		{
			var p = _positions[i];
			var (x, y, z) = RotationOps.Apply(sampler.SourceRotation(_cells[i]), p.X, p.Y, p.Z);
			_positions[i] = new Vector3((float)x, (float)y, (float)z);
			_cells[i] = BallGeoIndex.CellAt(_ball, _positions[i]);
			_changedPlate[i] |= surface.PlateOfCell[_cells[i]] != _initial.PlateOfCell[_origins[i]];
		}
	}

	internal object Measure(SculptingSurfaceState surface)
	{
		// 重放最终库存的挠曲响应，不修改实际地形。它已包含本轮剥蚀与沉积引起的载荷增量。
		var flexure = new float[surface.CellCount];
		new PlateLoadFlexure(_ball, _spec).Apply(surface, flexure, null, default);
		double offset = 0, changed = 0;
		for (int i = 0; i < _cells.Length; i++)
		{
			double weight = _areas[_origins[i]] / _totalArea;
			double chord = _ball.CellDirs[_origins[i]].DistanceTo(_positions[i]);
			offset += weight * 2 * SphericalFbmNoise.WorldRadiusKm * Math.Asin(Math.Min(1, chord / 2));
			if (_changedPlate[i]) changed += weight;
		}
		return new
		{
			InitialLandKm2 = _totalArea, MeanDisplacementKm = offset, ChangedPlateFraction = changed,
			Fixed = ElevationBudget(surface, flexure, _origins),
			Following = ElevationBudget(surface, flexure, _cells)
		};
	}

	object ElevationBudget(SculptingSurfaceState surface, float[] flexure, int[] samples)
	{
		double drowned = 0, start = 0, end = 0, basement = 0, crust = 0, exchange = 0, bending = 0;
		double lift = _spec.IsostaticMetersPerKm(CrustType.Continental);
		for (int i = 0; i < samples.Length; i++)
		{
			int origin = _origins[i], cell = samples[i];
			double weight = _areas[origin] / _totalArea;
			if (surface.HeightM[cell] <= surface.SeaLevelM) drowned += weight;
			start += weight * _initial.HeightM[origin];
			end += weight * surface.HeightM[cell];
			basement += weight * ((double)surface.BaseHeightM[cell] - _initial.BaseHeightM[origin]);
			bending += weight * flexure[cell];
			if (surface.ContinentalCrust == null) continue;
			var column = surface.ContinentalCrust[cell];
			// 先恢复被侵蚀的岩石，确保剥蚀只记在表层交换项中。
			crust += weight * lift * (column.VolumeKm3 + column.ErodedBedrockKm3
				- _spec.InitialContinentalThicknessKm * column.AreaKm2) / _areas[cell];
			exchange += weight * lift * column.SurfaceLoadKm3 / _areas[cell];
		}
		return new
		{
			SubmergedFraction = drowned, InitialHeightM = start, HeightM = end, BaseChangeM = basement,
			CrustSupportM = crust, SurfaceExchangeM = exchange, FlexureM = bending,
			OtherM = end - start - basement - crust - exchange - bending
		};
	}
}
