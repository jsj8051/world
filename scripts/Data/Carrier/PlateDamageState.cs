using System;
using System.Collections.Generic;
using System.Linq;

namespace World.Data;

/// <summary>Damage of the material sampled on the last committed surface. Candidates never mutate it.</summary>
internal sealed class PlateDamageState
{
	internal IReadOnlyList<float> Values { get; }
	internal PlateDamageState(IEnumerable<float> values)
	{
		var copy = values.ToArray();
		foreach (float value in copy)
			if (!float.IsFinite(value) || value < 0 || value > 1) throw new ArgumentException("Damage must be in [0, 1].", nameof(values));
		Values = Array.AsReadOnly(copy);
	}
}
