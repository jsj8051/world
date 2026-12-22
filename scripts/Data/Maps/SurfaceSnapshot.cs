using System;
using System.Collections.Generic;

namespace World.Data.Maps;

internal readonly record struct Float3Snapshot(float X, float Y, float Z)
{
	internal void Validate(string location, long index)
	{
		MapStructure.Finite(X, location + ".x", index);
		MapStructure.Finite(Y, location + ".y", index);
		MapStructure.Finite(Z, location + ".z", index);
	}
}

internal sealed class NullableFloat64Snapshot
{
	public SnapshotArray<byte> Validity { get; }
	public SnapshotArray<double> Values { get; }
	public int Count => Values.Count;
	public double? this[int index] => Validity[index] == 1 ? Values[index] : null;

	public NullableFloat64Snapshot(IEnumerable<byte> validity, IEnumerable<double> values)
	{
		Validity = new(MapStructure.Present(validity, "nullable.validity"));
		Values = new(MapStructure.Present(values, "nullable.values"));
	}

	internal void Validate(int count, string location, bool nonnegative = false)
	{
		string validityPath = location + ".validity";
		MapStructure.Length(Validity.Count, count, validityPath);
		MapStructure.Length(Values.Count, count, location + ".values");
		for (int i = 0; i < count; i++)
		{
			MapStructure.Require(Validity[i] <= 1, validityPath, "A validity mask must be 0 or 1.", index: i);
			// A masked slot is null, not an age/speed of zero; do not interpret its payload.
			if (Validity[i] == 0) continue;
			MapStructure.Finite(Values[i], location, i);
			if (nonnegative)
				MapStructure.Require(Values[i] >= 0, location, "A nonnegative value is required.", index: i);
		}
	}
}

internal sealed class SurfaceSnapshot
{
	public SnapshotArray<CrustType> SurfaceCrustType { get; }
	public SnapshotArray<Float3Snapshot> MotionOmega { get; }

	public SurfaceSnapshot(IEnumerable<CrustType> surfaceCrustType, IEnumerable<Float3Snapshot> motionOmega)
	{
		SurfaceCrustType = new(MapStructure.Present(surfaceCrustType, "surface.surfaceCrustType"));
		MotionOmega = new(MapStructure.Present(motionOmega, "surface.motionOmega"));
	}

	public void Validate(int cellCount, int plateCount)
	{
		MapStructure.Require(cellCount >= 0 && plateCount >= 0, "surface", "Counts must be nonnegative.");
		MapStructure.Length(SurfaceCrustType.Count, cellCount, "surface.surfaceCrustType");
		MapStructure.Length(MotionOmega.Count, plateCount, "surface.motionOmega");
		for (int i = 0; i < cellCount; i++) MapGeologyWire.ToCrustType(SurfaceCrustType[i]);
		for (int i = 0; i < plateCount; i++) MotionOmega[i].Validate("surface.motionOmega", i);
	}
}
