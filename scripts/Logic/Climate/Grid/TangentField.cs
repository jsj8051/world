using System;
using Godot;

namespace World.Logic;

/// <summary>球面气候场的局部北向和东向单位基。</summary>
internal static class TangentField
{
	/// <summary>该点的北向切向量（极点退化时取任意切向）。</summary>
	public static Vector3 NorthTangent(Vector3 r)
	{
		var up = Vector3.Up;
		var north = up - r * r.Dot(up);
		if (north.LengthSquared() < 1e-9f)
		{
			var axis = MathF.Abs(r.X) < 0.9f ? Vector3.Right : Vector3.Forward;
			north = axis - r * r.Dot(axis);
		}
		return north.Normalized();
	}

	/// <summary>该点的东向切向量（由北向基旋转 90°）。</summary>
	public static Vector3 EastTangent(Vector3 r, Vector3 north) => r.Cross(north).Normalized();
}
