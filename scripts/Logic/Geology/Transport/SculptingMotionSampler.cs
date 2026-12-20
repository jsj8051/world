using System;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>Forward material footprints and backward surface sampling share the same resolved source motion.</summary>
internal sealed class SculptingMotionSampler
{
	readonly Ball _ball;
	readonly PlateMovementResult _movement;
	readonly RotationD[] _forward;
	readonly RotationD[] _coverageSteps;

	internal SculptingMotionSampler(Ball ball, PlateMovementResult movement, PlateCoverageMotion coverage = null)
	{
		_ball = ball; _movement = movement;
		_forward = new RotationD[movement.Plates.Count];
		_coverageSteps = coverage?.InverseSteps;
		for (int plate = 0; plate < _forward.Length; plate++) _forward[plate] = RotationOps.Inverse(
			_coverageSteps?[plate] ?? movement.InverseSurfaceMoves[plate]);
	}

	internal RotationD SourceRotation(int cell)
	{
		int plate = _movement.Source.Surface.PlateOfCell[cell];
		return _coverageSteps?[plate] == null && _movement.Deformation is { } deformation
			? deformation.NodeRotations[deformation.NodeOfCell[cell]] : _forward[plate];
	}

	internal Vector3 ProjectSource(int cell) => Apply(SourceRotation(cell), _ball.CellDirs[cell]);

	internal Vector3 Backtrack(int plate, Vector3 destination)
	{
		if (_coverageSteps?[plate] is { } inverse) return Apply(inverse, destination);
		Vector3 source = Apply(_movement.InverseSurfaceMoves[plate], destination);
		if (_movement.Deformation == null) return source;
		for (int iteration = 0; iteration < 6; iteration++)
		{
			Vector3 turn = SampleTurn(plate, source);
			var (x, y, z) = RotationOps.ApplyRotationVector(-turn.X, -turn.Y, -turn.Z, destination.X, destination.Y, destination.Z);
			var next = new Vector3((float)x, (float)y, (float)z);
			if (next.DistanceSquaredTo(source) < 1e-14f) return next;
			source = next;
		}
		return source;
	}

	Vector3 SampleTurn(int plate, Vector3 direction)
	{
		var deformation = _movement.Deformation;
		var owners = _movement.Source.Surface.PlateOfCell;
		int cell = BallGeoIndex.CellAt(_ball, direction);
		if (owners[cell] == plate && direction.DistanceSquaredTo(_ball.CellDirs[cell]) < 1e-14f)
			return deformation.NodeTurns[deformation.NodeOfCell[cell]];
		double sumX = 0, sumY = 0, sumZ = 0, total = 0;
		Add(cell);
		foreach (int neighbor in _ball.CellNeighbors[cell]) Add(neighbor);
		return total > 0 ? new Vector3((float)(sumX / total), (float)(sumY / total), (float)(sumZ / total))
			: PlateKinematics.TurnVector(_movement.Rotations[plate]);

		void Add(int sample)
		{
			if (owners[sample] != plate) return;
			double distance = direction.DistanceSquaredTo(_ball.CellDirs[sample]);
			double weight = 1 / Math.Max(1e-12, distance * distance);
			var turn = deformation.NodeTurns[deformation.NodeOfCell[sample]];
			sumX += turn.X * weight; sumY += turn.Y * weight; sumZ += turn.Z * weight; total += weight;
		}
	}

	static Vector3 Apply(RotationD rotation, Vector3 point)
	{
		var (x, y, z) = RotationOps.Apply(rotation, point.X, point.Y, point.Z);
		return new Vector3((float)x, (float)y, (float)z);
	}
}
