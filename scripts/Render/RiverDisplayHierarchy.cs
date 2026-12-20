using System;
using System.Collections.Generic;
using World.Logic;

namespace World.Render;

/// <summary>河流地图符号的四档重要性；年均流量定级，下游继承上游等级以保持远景连通。</summary>
internal static class RiverDisplayHierarchy
{
	// 0 细支流，1 区域支流，2 区域干流，3 大河。旧地图缺少流量时使用汇水面积。
	internal static int[] Build(RiverNetwork rivers)
	{
		ArgumentNullException.ThrowIfNull(rivers);
		int count = rivers.Downstream.Length;
		var grades = new int[count];
		var pending = new int[count];
		for (int cell = 0; cell < count; cell++)
		{
			if (rivers.IsRiver[cell])
				grades[cell] = Classify(rivers.DischargeM3s(cell), rivers.FlowAccumKm2[cell]);
			int target = rivers.Downstream[cell];
			if (target >= 0) pending[target]++;
		}
		var ready = new Queue<int>();
		for (int cell = 0; cell < count; cell++)
			if (pending[cell] == 0) ready.Enqueue(cell);
		while (ready.TryDequeue(out int cell))
		{
			int target = rivers.Downstream[cell];
			if (target < 0) continue;
			grades[target] = Math.Max(grades[target], grades[cell]);
			if (--pending[target] == 0) ready.Enqueue(target);
		}
		return grades;
	}

	internal static int Classify(double meanDischargeM3s, double catchmentKm2)
	{
		if (double.IsFinite(meanDischargeM3s))
			return meanDischargeM3s >= 10000 ? 3 : meanDischargeM3s >= 1000 ? 2 : meanDischargeM3s >= 100 ? 1 : 0;
		return catchmentKm2 >= 4000000 ? 3 : catchmentKm2 >= 1000000 ? 2 : catchmentKm2 >= 250000 ? 1 : 0;
	}

	internal static float Width(int grade, double dischargeM3s)
		=> Math.Max(RiverSymbolWidth.ForDischarge(dischargeM3s), grade switch { 3 => 3f, 2 => 2.1f, 1 => 1.4f, _ => .9f });
}
