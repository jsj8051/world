using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using World.Data;

namespace World.Logic;

/// <summary>Dimensionless per-round contact tractions. These are displacement-driven loads, not forces in newtons.</summary>
internal static class PlateBoundaryLoading
{
	internal static Vector3[] Build(PlateMechanicalMesh mesh, IReadOnlyList<int> owners,
		IReadOnlyList<PlateRotation> rotations, CancellationToken cancellation)
	{
		var turns = new Vector3[rotations.Count];
		for (int i = 0; i < turns.Length; i++) turns[i] = PlateKinematics.TurnVector(rotations[i]);
		var torque = new Vector3[owners.Count];
		for (int index = 0; index < mesh.Edges.Length; index++)
		{
			if ((index & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var edge = mesh.Edges[index];
			int first = owners[edge.First], second = owners[edge.Second];
			if (first == second || turns[first] == turns[second]) continue;
			var a = mesh.Ball.CellDirs[edge.First];
			var b = mesh.Ball.CellDirs[edge.Second];
			var midpoint = (a + b).Normalized();
			var normal = (b - a).Normalized();
			var relative = (turns[second] - turns[first]).Cross(midpoint);
			float normalMotion = relative.Dot(normal);
			// Compression transmits push; tension couples less strongly across a separating contact.
			var traction = normal * normalMotion * (normalMotion > 0 ? .5f : 1f)
				+ .25f * (relative - normal * normalMotion);
			var moment = midpoint.Cross(traction) * edge.Length;
			torque[edge.First] += moment;
			torque[edge.Second] -= moment;
		}
		return torque;
	}
}
