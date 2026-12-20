using System;
using System.Collections.Generic;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>Fragment reference pose and load-limited rotational release, independent of pipeline modules.</summary>
internal static class PlateFragmentMotion
{
	internal static SpherePointD ReferenceSeed(Vector3 center, SculptingPlateState plate)
	{
		if (center.LengthSquared() < 1e-10f) return plate.ReferenceSeed;
		double length = Math.Sqrt((double)center.X * center.X + (double)center.Y * center.Y + (double)center.Z * center.Z);
		return RotationOps.Apply(RotationOps.Inverse(plate.Orientation), new SpherePointD(center.X / length, center.Y / length, center.Z / length));
	}

	internal static float ReleaseScale(Vector3 parentTurn, float maximumResponse, IReadOnlyList<PlateRotation> rotations)
	{
		float drive = 0;
		foreach (var rotation in rotations)
			drive = Math.Max(drive, (PlateKinematics.TurnVector(rotation) - parentTurn).Length());
		return maximumResponse > 0 ? Math.Min(1, drive / maximumResponse) : 0;
	}
}
