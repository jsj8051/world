using System;

namespace World.Utils;

/// <summary>A finite double-precision vector, with no unit-length constraint.</summary>
public sealed class SphereVectorD
{
    public double X { get; }
    public double Y { get; }
    public double Z { get; }

    /// <summary>Creates a vector; zero is valid but nonfinite components are rejected.</summary>
    public SphereVectorD(double x, double y, double z)
    {
        X = x; Y = y; Z = z;
        Validate();
    }

    /// <summary>Rechecks finite components without changing their magnitude.</summary>
    public void Validate()
    {
        if (!double.IsFinite(X) || !double.IsFinite(Y) || !double.IsFinite(Z))
            throw new ArgumentException("SphereVectorD components must be finite.");
    }
}
