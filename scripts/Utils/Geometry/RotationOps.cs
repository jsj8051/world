using System;

namespace World.Utils;

/// <summary>双精度主动旋转；Compose(after, before) 先执行 before，再执行 after。</summary>
public static class RotationOps
{
	/// <summary>单位四元数的逆旋转。</summary>
	public static RotationD Inverse(RotationD rotation)
		=> new(-rotation.X, -rotation.Y, -rotation.Z, rotation.W);

	/// <summary>单位轴 + 任意有限弧度构造旋转，不引入时间或速度。</summary>
	public static RotationD FromAxisAngle(SpherePointD axis, double angleRadians)
	{
		if (axis == null) throw new ArgumentNullException(nameof(axis));
		if (!double.IsFinite(angleRadians)) throw new ArgumentOutOfRangeException(nameof(angleRadians));
		double half = Math.IEEERemainder(angleRadians, 2 * Math.PI) / 2;
		double sin = Math.Sin(half);
		return Normalize(axis.X * sin, axis.Y * sin, axis.Z * sin, Math.Cos(half));
	}

	/// <summary>组合两个姿态并归一化，避免多轮乘法累积浮点长度误差。</summary>
	public static RotationD Compose(RotationD after, RotationD before)
	{
		if (after == null) throw new ArgumentNullException(nameof(after));
		if (before == null) throw new ArgumentNullException(nameof(before));
		return Normalize(
			after.W * before.X + after.X * before.W + after.Y * before.Z - after.Z * before.Y,
			after.W * before.Y - after.X * before.Z + after.Y * before.W + after.Z * before.X,
			after.W * before.Z + after.X * before.Y - after.Y * before.X + after.Z * before.W,
			after.W * before.W - after.X * before.X - after.Y * before.Y - after.Z * before.Z);
	}

	/// <summary>把单位方向从参考坐标系旋转到当前坐标系。</summary>
	public static SpherePointD Apply(RotationD rotation, SpherePointD direction)
	{
		if (rotation == null) throw new ArgumentNullException(nameof(rotation));
		if (direction == null) throw new ArgumentNullException(nameof(direction));
		var (x, y, z) = Apply(rotation, direction.X, direction.Y, direction.Z);
		double length = Math.Sqrt(x * x + y * y + z * z);
		return new SpherePointD(x / length, y / length, z / length);
	}

	/// <summary>旋转笛卡尔向量，保留长度。</summary>
	public static (double X, double Y, double Z) Apply(RotationD rotation, double x, double y, double z)
		=> ApplyQuaternion(rotation.X, rotation.Y, rotation.Z, rotation.W, x, y, z);

	/// <summary>旋转向量的方向为轴、长度为弧度；直接旋转向量，不分配轴或四元数对象。</summary>
	internal static (double X, double Y, double Z) ApplyRotationVector(double rx, double ry, double rz,
		double x, double y, double z)
	{
		double length = Math.Sqrt(rx * rx + ry * ry + rz * rz);
		if (length == 0) return (x, y, z);
		double half = Math.IEEERemainder(length, Math.Tau) / 2, scale = Math.Sin(half) / length;
		return ApplyQuaternion(rx * scale, ry * scale, rz * scale, Math.Cos(half), x, y, z);
	}

	static (double X, double Y, double Z) ApplyQuaternion(double qx, double qy, double qz, double qw,
		double x, double y, double z)
	{
		double tx = 2 * (qy * z - qz * y), ty = 2 * (qz * x - qx * z), tz = 2 * (qx * y - qy * x);
		return (x + qw * tx + qy * tz - qz * ty,
			y + qw * ty + qz * tx - qx * tz, z + qw * tz + qx * ty - qy * tx);
	}

	static RotationD Normalize(double x, double y, double z, double w)
	{
		double length = Math.Sqrt(x * x + y * y + z * z + w * w);
		return new RotationD(x / length, y / length, z / length, w / length);
	}
}
