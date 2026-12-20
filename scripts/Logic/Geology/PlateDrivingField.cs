using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>由初始运动构造固定于世界网格的背景流。分合后按现有领地汇总基底牵引和洋壳俯冲牵引。</summary>
internal sealed class PlateDrivingField
{
	const double SlabReachKm = 660;
	readonly Ball _ball;
	readonly double[] _areas;
	readonly Vector3[] _background;
	readonly double _response, _initialAge, _maximumAge, _relativeTurn;

	internal PlateDrivingField(Ball ball, SculptingSurfaceState initial, IReadOnlyList<PlateRotation> plan, EvolutionSpec spec)
	{
		_ball = ball;
		_areas = ball.ExactCellAreasKm2.ToArray();
		_response = 1 - Math.Exp(-spec.StepYears / 1e6 / spec.TectonicRelaxationMa);
		_initialAge = spec.InitialOceanAgeMa;
		_maximumAge = spec.MaxCoolingAgeMa;
		var turns = plan.Select(PlateKinematics.TurnVector).ToArray();
		_background = initial.PlateOfCell.Select(id => turns[id]).ToArray();
		var mean = WeightedMean(_background, _areas);
		double variance = 0;
		for (int i = 0; i < _areas.Length; i++)
			variance += _areas[i] * (_background[i] - mean).LengthSquared();
		_relativeTurn = Math.Sqrt(variance / _areas.Sum());
	}

	internal void Apply(WorldSculptingState source, PlateRotation[] rotations, CancellationToken cancellation)
	{
		if (_relativeTurn < 1e-9) return;
		var surface = source.Surface;
		var thermal = source.ModuleStates.Find<OceanThermalState>();
		var turns = rotations.Select(PlateKinematics.TurnVector).ToArray();
		var actual = source.Plates.Select((plate, i) => plate.RotationOverride == null
			? turns[i] : PlateKinematics.TurnVector(plate.RotationOverride)).ToArray();
		var areas = new double[turns.Length];
		var drag = new Accumulator[turns.Length];
		var pulls = new Accumulator[turns.Length];
		var slabs = new double[turns.Length];
		for (int i = 0; i < _areas.Length; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			int plate = surface.PlateOfCell[i];
			areas[plate] += _areas[i];
			if (surface.CrustTypes[i] != CrustType.Oceanic) continue;
			// 只通过洋底耦合背景流，整板惯性仍按所有领地面积计算。
			drag[plate].Add(_background[i] - turns[plate], _areas[i]);
			foreach (int j in _ball.CellNeighbors[i])
			{
				int other = surface.PlateOfCell[j];
				if (plate == other || !IsDescending(i, j, surface, thermal, source.Plates)) continue;
				var a = _ball.CellDirs[i]; var b = _ball.CellDirs[j];
				var moment = (a + b).Normalized().Cross((b - a).Normalized());
				double closing = (actual[plate] - actual[other]).Dot(moment);
				if (closing <= 0) continue;
				double edge = (_areas[i] + _areas[j]) / (3 * SphericalFbmNoise.WorldRadiusKm * a.DistanceTo(b));
				double age = thermal?.Columns[i].AgeMa ?? _initialAge;
				double cold = Math.Sqrt(Math.Min(age / _maximumAge, 1));
				double engaged = Math.Min(closing / _relativeTurn, 1);
				double area = edge * SlabReachKm;
				pulls[plate].Add(moment, area * cold * engaged * _relativeTurn);
				slabs[plate] += area;
			}
		}
		var change = new Vector3[turns.Length];
		for (int p = 0; p < turns.Length; p++)
		{
			if (areas[p] <= 0) continue;
			change[p] = drag[p].Divide(areas[p]) + pulls[p].Divide(areas[p] + slabs[p]);
		}
		// Remove the common rotation mode; a small fragment cannot accelerate without bound.
		var common = WeightedMean(change, areas);
		for (int p = 0; p < turns.Length; p++)
			if (areas[p] > 0 && change[p] != common)
				rotations[p] = PlateKinematics.Rotation(p, turns[p] + (change[p] - common) * (float)_response);
	}

	static bool IsDescending(int cell, int other, SculptingSurfaceState surface, OceanThermalState thermal,
		IReadOnlyList<SculptingPlateState> plates)
	{
		if (surface.CrustTypes[other] == CrustType.Continental) return true;
		if (thermal != null && thermal.Columns[cell].AgeMa != thermal.Columns[other].AgeMa)
			return thermal.Columns[cell].AgeMa > thermal.Columns[other].AgeMa;
		var a = plates[surface.PlateOfCell[cell]]; var b = plates[surface.PlateOfCell[other]];
		return a.Density != b.Density ? a.Density > b.Density : a.PlateId > b.PlateId;
	}

	static Vector3 WeightedMean(Vector3[] turns, double[] areas)
	{
		var sum = new Accumulator();
		for (int i = 0; i < turns.Length; i++) sum.Add(turns[i], areas[i]);
		return sum.Divide(areas.Sum());
	}

	struct Accumulator
	{
		double _x, _y, _z;
		internal void Add(Vector3 turn, double weight)
		{
			_x += weight * turn.X;
			_y += weight * turn.Y;
			_z += weight * turn.Z;
		}
		internal Vector3 Divide(double total) => new((float)(_x / total), (float)(_y / total), (float)(_z / total));
	}
}
