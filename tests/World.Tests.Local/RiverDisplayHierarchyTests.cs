using System;
using System.Linq;
using World.Data;
using World.Logic;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class RiverDisplayHierarchyTests
{
	internal static void WholeBranchesKeepWaterAndDirection()
	{
		var facts = MapSamples.Generate(3, new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike }).Facts;
		var graph = facts.RiverTopology;
		var rivers = facts.Rivers;
		var grades = RiverDisplayHierarchy.Build(facts);
		var edges = new bool[grades.Length];
		foreach (var line in facts.RiverLines.LineCells)
			for (int k = 1; k < line.Length; k++)
			{
				int cell = line[k - 1];
				Program.True(!edges[cell] && graph.DownstreamRiver[cell] == line[k], "每条有向河边只存一次");
				edges[cell] = true;
			}
		CheckSplitTangents(facts);
		int hidden = 0, visible = 0, seasonal = 0;
		for (int cell = 0; cell < grades.Length; cell++)
		{
			int next = graph.DownstreamRiver[cell];
			Program.True(edges[cell] == (next >= 0), "唯一河段覆盖完整河图");
			if (next >= 0)
			{
				Program.True(grades[next] >= grades[cell], "所有视距的可见支流均有下游");
				if (graph.MainInflow[next] == cell)
					Program.True(grades[next] == grades[cell], "主支经过汇流点仍是同一等级");
			}
			if (!facts.FinalLand[cell] || facts.EnvironmentByCell[cell].Terrain == Landform.Lake) continue;
			var best = WaterAccess.None;
			foreach (int i in facts.Ball.CellNeighbors[cell].Append(cell))
			{
				if (facts.EnvironmentByCell[i].Terrain == Landform.Lake ||
					rivers.IsRiver[i] && !rivers.IsSeasonal(i)) best = WaterAccess.Perennial;
				else if (rivers.IsSeasonal(i) && best == WaterAccess.None) best = WaterAccess.Seasonal;
			}
			Program.True(facts.WaterAccessByCell[cell] == best, "按邻近水源的稳定性取水，湖岸与常年河优先");
			if (best == WaterAccess.Seasonal) seasonal++;
			if (!rivers.IsRiver[cell]) continue;
			if (grades[cell] < 0) hidden++;
			else visible++;
		}
		Program.True(hidden > 0 && visible > 0 && seasonal > 0, "样本应含隐藏水道、地图河流与季节取水区");
	}

	static void CheckSplitTangents(WorldFacts facts)
	{
		var graph = facts.RiverTopology;
		var byStart = facts.RiverLines.LineCells.ToDictionary(line => line[0]);
		int checkedJoins = 0;
		foreach (var line in facts.RiverLines.LineCells)
		{
			int end = line[^1];
			if (line.Length < 2 || graph.UpstreamCount[end] < 2 || graph.MainInflow[end] != line[^2]) continue;
			var continuation = byStart[end];
			if (continuation.Length < 2) continue;
			var whole = new RiverDisplayPath(facts, new ReadOnlyRow<int>(line.Concat(continuation.Skip(1)).ToArray()));
			var before = new RiverDisplayPath(facts, line);
			var after = new RiverDisplayPath(facts, continuation);
			Program.True(whole.Points.SequenceEqual(before.Points.Concat(after.Points.Skip(1))),
				"汇流两端共用主支控制点，分段采样应与连采相同");
			checkedJoins++;
		}
		Program.True(checkedJoins > 0, "样本应包含主干连续的汇合点");
	}

	internal static void MeanFlowDefinesFourGrades()
	{
		foreach (var sample in new (double Flow, int Grade)[] { (10, 0), (99, 0), (100, 1), (1000, 2), (10000, 3) })
			Program.True(RiverDisplayHierarchy.Classify(sample.Flow) == sample.Grade,
				"有流量时按年均流量定级，不能被大而干旱的流域面积抬高");

	}

	internal static void SymbolWidthsSeparateSmallStreamsFromLargeRivers()
	{
		float small = RiverDisplayHierarchy.Width(0, 10), large = RiverDisplayHierarchy.Width(3, 10000);
		Program.True(small < 1.1f && large >= 3 && large > 2 * small, "支流与大河具有可辨识的宽度差异");
		Program.True(RiverDisplayHierarchy.Width(2, 0) >= 2.1f, "干涸河床保留其年均等级的符号宽度");
	}
}
