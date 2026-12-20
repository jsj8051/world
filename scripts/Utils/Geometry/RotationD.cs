using System;

namespace World.Utils;

/// <summary>A double-precision unit quaternion; no rotation or integration behavior is provided.</summary>
public sealed class RotationD
{
    /// <summary>The identity orientation.</summary>
    public static RotationD Identity { get; } = new(0, 0, 0, 1);
    public double X { get; }
    public double Y { get; }
    public double Z { get; }
    public double W { get; }

    /// <summary>Creates an orientation; the length must differ from one by at most 1e-12.</summary>
    /// <exception cref="ArgumentException">The quaternion is nonfinite or not normalized.</exception>
    public RotationD(double x, double y, double z, double w)
    {
        X = x; Y = y; Z = z; W = w;
        Validate();
    }

    /// <summary>Rechecks the unit quaternion invariant without silently normalizing it.</summary>
    public void Validate()
    {
        double length = Math.Sqrt(X * X + Y * Y + Z * Z + W * W);
        if (!double.IsFinite(X) || !double.IsFinite(Y) || !double.IsFinite(Z)
            || !double.IsFinite(W) || !double.IsFinite(length) || Math.Abs(length - 1) > 1e-12)
            throw new ArgumentException("RotationD must be finite and unit length.");
    }
}
