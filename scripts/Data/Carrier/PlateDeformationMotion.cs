using System;
using System.Collections.Generic;
using Godot;
using World.Utils;

namespace World.Data;

/// <summary>Immutable source-cell motion for one round, with an area-weighted rigid turn and local deformation per plate.</summary>
internal sealed class PlateDeformationMotion
{
	internal IReadOnlyList<int> NodeOfCell { get; }
	internal IReadOnlyList<Vector3> NodeTurns { get; }
	internal IReadOnlyList<RotationD> NodeRotations { get; }
	internal IReadOnlyList<PlateRotation> MeanRotations { get; }
	internal IReadOnlyList<double> MaximumDeviationRad { get; }
	internal bool HasLocalDeformation { get; }

	internal PlateDeformationMotion(IReadOnlyList<int> owners, IReadOnlyList<double> areas,
		int[] nodeOfCell, Vector3[] nodeTurns, int plateCount)
	{
		NodeOfCell = Array.AsReadOnly((int[])nodeOfCell.Clone());
		NodeTurns = Array.AsReadOnly((Vector3[])nodeTurns.Clone());
		var means = new Vector3[plateCount]; var totalAreas = new double[plateCount];
		var sumX = new double[plateCount]; var sumY = new double[plateCount]; var sumZ = new double[plateCount];
		for (int cell = 0; cell < owners.Count; cell++)
		{
			int plate = owners[cell]; totalAreas[plate] += areas[cell];
			var turn = nodeTurns[nodeOfCell[cell]];
			sumX[plate] += turn.X * areas[cell]; sumY[plate] += turn.Y * areas[cell]; sumZ[plate] += turn.Z * areas[cell];
		}
		var rotations = new PlateRotation[plateCount];
		for (int plate = 0; plate < plateCount; plate++)
		{
			if (totalAreas[plate] > 0) means[plate] = new Vector3((float)(sumX[plate] / totalAreas[plate]),
				(float)(sumY[plate] / totalAreas[plate]), (float)(sumZ[plate] / totalAreas[plate]));
			rotations[plate] = Turn(plate, means[plate]);
		}
		MeanRotations = Array.AsReadOnly(rotations);
		var deviations = new double[plateCount];
		for (int cell = 0; cell < owners.Count; cell++)
			deviations[owners[cell]] = Math.Max(deviations[owners[cell]], (nodeTurns[nodeOfCell[cell]] - means[owners[cell]]).Length());
		MaximumDeviationRad = Array.AsReadOnly(deviations);
		foreach (double deviation in deviations) HasLocalDeformation |= deviation > 1e-6;
		var nodeRotations = new RotationD[nodeTurns.Length];
		for (int node = 0; node < nodeTurns.Length; node++)
		{
			var turn = Turn(0, nodeTurns[node]); nodeRotations[node] = RotationOps.FromAxisAngle(turn.Axis, turn.AngleRadians);
		}
		NodeRotations = Array.AsReadOnly(nodeRotations);
	}

	static PlateRotation Turn(int plate, Vector3 vector)
	{
		double length = Math.Sqrt((double)vector.X * vector.X + (double)vector.Y * vector.Y + (double)vector.Z * vector.Z);
		return length == 0 ? new PlateRotation(plate, new SpherePointD(0, 1, 0), 0)
			: new PlateRotation(plate, new SpherePointD(vector.X / length, vector.Y / length, vector.Z / length), length);
	}
}
