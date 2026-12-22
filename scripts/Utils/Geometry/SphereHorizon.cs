using System;
using Godot;

namespace World.Utils;

/// <summary>从球外观察时，未被同心内球遮挡的方向范围。所有坐标相对球心。</summary>
internal readonly record struct SphereHorizon(Vector3 Direction, float HalfAngle)
{
	internal static SphereHorizon Unrestricted => new(Vector3.Zero, MathF.PI);

	internal static SphereHorizon FromEye(Vector3 eye, float radius, float innerRadiusRatio, float marginRatio)
	{
		float distance = eye.Length();
		if (distance <= radius || innerRadiusRatio <= 0f) return Unrestricted;
		float ratio = MathF.Min(innerRadiusRatio, 1f);
		// 视线与内球相切。球心到相机、到外球上最远可见点的夹角等于两段切线对应的圆心角之和。
		float tangent = MathF.Acos(radius * ratio / distance);
		float rim = MathF.Acos(ratio);
		return new SphereHorizon(eye / distance, tangent + rim * MathF.Max(1f, marginRatio));
	}

	internal bool Intersects(Vector3 axis, float angularRadius)
	{
		float limit = HalfAngle + angularRadius;
		return limit >= MathF.PI || Direction.Dot(axis) >= MathF.Cos(limit) - 1e-6f;
	}
}
