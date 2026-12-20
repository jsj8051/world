using System;

namespace World.Utils;

/// <summary>A finite unit direction in double precision; construction never normalizes invalid input.</summary>
public sealed class SpherePointD
{
    public double X { get; }
    public double Y { get; }
    public double Z { get; }

    /// <summary>Creates a direction; the length must differ from one by at most 1e-12.</summary>
    /// <exception cref="ArgumentException">Components are nonfinite or the direction is not unit length.</exception>
    public SpherePointD(double x, double y, double z)
    {
        X = x; Y = y; Z = z;
        Validate();
    }

    /// <summary>Checks finite components and the unit-length invariant again at an ownership boundary.</summary>
    public void Validate()
    {
        double length = Math.Sqrt(X * X + Y * Y + Z * Z);
        if (!double.IsFinite(X) || !double.IsFinite(Y) || !double.IsFinite(Z)
            || !double.IsFinite(length) || Math.Abs(length - 1) > 1e-12)
            throw new ArgumentException("SpherePointD must be finite and unit length.");
    }
}
