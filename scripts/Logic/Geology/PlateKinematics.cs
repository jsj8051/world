using System;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>World-axis rotation vectors used by prescribed plate motion and mechanical responses.</summary>
internal static class PlateKinematics
{
	internal static double RadiansPerOmegaStep(EvolutionSpec spec)
		=> spec.LegacyOmegaScaleRadPerMa * (spec.StepYears / 1e6);

	internal static Vector3 TurnVector(PlateRotation rotation)
		=> new Vector3((float)rotation.Axis.X, (float)rotation.Axis.Y, (float)rotation.Axis.Z)
			* (float)Math.IEEERemainder(rotation.AngleRadians, Math.Tau);

	internal static PlateRotation Rotation(int plate, Vector3 turn)
	{
		double length = Math.Sqrt((double)turn.X * turn.X + (double)turn.Y * turn.Y + (double)turn.Z * turn.Z);
		return length == 0 ? new PlateRotation(plate, new SpherePointD(0, 1, 0), 0)
			: new PlateRotation(plate, new SpherePointD(turn.X / length, turn.Y / length, turn.Z / length), length);
	}
}
