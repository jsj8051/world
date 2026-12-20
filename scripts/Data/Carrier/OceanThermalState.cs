using System;
using System.Collections.Generic;

namespace World.Data;

/// <summary>洋底的冷却年龄和基底已计入的参考年龄，单位 Ma。陆壳格不持有洋龄。</summary>
internal sealed class OceanThermalState
{
	internal readonly record struct Column(double AgeMa, double ReferenceAgeMa, double CoolingFraction = 1);
	internal IReadOnlyList<Column> Columns { get; }

	internal OceanThermalState(Column[] columns)
	{
		foreach (var c in columns)
			if (!(c.ReferenceAgeMa >= 0 && c.AgeMa >= c.ReferenceAgeMa && double.IsFinite(c.AgeMa)
				&& c.CoolingFraction >= 0 && c.CoolingFraction <= 1))
				throw new ArgumentException("洋龄或参考年龄无效。");
		Columns = Array.AsReadOnly((Column[])columns.Clone());
	}
}
