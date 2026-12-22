using System;
using System.Collections.Generic;
using World.Logic;
using World.H3Grid;

namespace World.Render;

/// <summary>按完整支流确定可见视距。-1 为地图上省略的小水道，0/1/2 为近、中、远景。</summary>
internal static class RiverDisplayHierarchy
{
	internal static int[] Build(WorldFacts facts)
	{
		var rivers = facts.Rivers;
		var graph = facts.RiverTopology;
		var dirs = facts.Ball.CellDirs;
		var grades = new int[dirs.Length];
		Array.Fill(grades, -1);
		var islandArea = new double[facts.FinalLandmassCount];
		var areas = facts.Ball.ExactCellAreasKm2;
		for (int i = 0; i < dirs.Length; i++)
			if (facts.FinalLand[i]) islandArea[facts.FinalLandmassId[i]] += areas[i];

		// 一条支流到首次并入另一条干流为止。每条边只累计一次。
		var branchEnds = new List<int>(graph.Sources.Count);
		foreach (int source in graph.Sources)
		{
			double length = 0;
			int end = source;
			while (true)
			{
				int next = rivers.Downstream[end];
				if (next < 0) break;
				length += SpatialScale.DistanceKm(dirs[end], dirs[next]);
				if (graph.MainInflow[next] != end) break;
				end = next;
			}
			branchEnds.Add(end);
			int target = rivers.Downstream[end];
			bool coast = target >= 0 && !facts.FinalLand[target];
			int grade = Visibility(length, rivers.DischargeM3s(end), coast, islandArea[facts.FinalLandmassId[end]]);
			// 较大支流汇入较低等级的河时，从接入点一直补到出口。
			for (int i = source; i >= 0 && grades[i] < grade; i = graph.DownstreamRiver[i])
				grades[i] = grade;
		}
		// 补齐被提升的接收河上游，保证同一主支在汇流点前后同级。
		foreach (int end in branchEnds)
			for (int i = end; i >= 0; i = graph.MainInflow[i]) grades[i] = grades[end];
		return grades;
	}

	static int Visibility(double lengthKm, double flow, bool coast, double landAreaKm2)
	{
		if (lengthKm >= (coast ? 1050 : 850) && flow >= 1000) return flow >= 10000 ? 3 : 2;
		if (lengthKm >= (coast ? 550 : 400) && flow >= 300) return 1;
		if (lengthKm >= (coast ? 360 : 240) && flow >= 100) return 0;
		// 独立小岛只有短谷，按岛的尺度保留有来水的主要河流。
		if (coast && landAreaKm2 < 250000 && lengthKm >= Math.Max(75, Math.Sqrt(landAreaKm2) * 0.5)
			&& flow >= 60) return 0;
		return -1;
	}

	internal static int Classify(double meanDischargeM3s)
		=> meanDischargeM3s >= 10000 ? 3 : meanDischargeM3s >= 1000 ? 2 : meanDischargeM3s >= 100 ? 1 : 0;

	internal static float Width(int grade, double dischargeM3s)
		=> Math.Max(RiverSymbolWidth.ForDischarge(dischargeM3s), grade switch { 3 => 3f, 2 => 2.1f, 1 => 1.4f, _ => .9f });
}
