using System;
using System.Linq;
using World.Logic;
using World.Render;

namespace World.Tests;

internal static class RiverDisplayHierarchyTests
{
	internal static void MeanFlowAndLegacyCatchmentDefineFourGrades()
	{
		foreach (var sample in new (double Flow, int Grade)[] { (10, 0), (99, 0), (100, 1), (1000, 2), (10000, 3) })
			Program.True(RiverDisplayHierarchy.Classify(sample.Flow, 1e8) == sample.Grade,
				"有流量时按年均流量定级，不能被大而干旱的流域面积抬高");
		foreach (var sample in new (double Area, int Grade)[] { (70800, 0), (250000, 1), (1000000, 2), (4000000, 3) })
			Program.True(RiverDisplayHierarchy.Classify(double.NaN, sample.Area) == sample.Grade,
				"旧地图缺少流量时使用物理汇水面积");
	}

	internal static void DownstreamInheritsGradeAcrossDryGapsAndConfluences()
	{
		// 0 → 2 → 3 → 4；1 → 3。2 是未达判河阈值的中间格，4 为出口。
		int[] downstream = { 2, 3, 3, 4, -1 };
		float[] discharge = { 1200, 12, 0, 30, 0 };
		bool[] mapped = { true, true, false, true, true };
		var routing = HydrologyRoutingSurface.FromSaved(false, new float[5], new float[5], 0, 0, 0);
		var rivers = RiverNetwork.FromSaved(downstream, new int[5], new double[5], mapped, 0,
			new float[5], new double[5], 0, 0, routing, new[] { discharge });
		int[] grades = RiverDisplayHierarchy.Build(rivers);
		Program.True(grades.SequenceEqual(new[] { 2, 0, 2, 2, 2 }),
			"下游即使失水或穿过未标记格也保留上游等级，小支流不被反向提升");
		Program.True(downstream.SequenceEqual(new[] { 2, 3, 3, 4, -1 })
			&& discharge.SequenceEqual(new float[] { 1200, 12, 0, 30, 0 }), "显示分级只读世界事实");
	}

	internal static void SymbolWidthsSeparateSmallStreamsFromLargeRivers()
	{
		float small = RiverDisplayHierarchy.Width(0, 10), large = RiverDisplayHierarchy.Width(3, 10000);
		Program.True(small < 1.1f && large >= 3 && large > 2 * small, "支流与大河具有可辨识的宽度差异");
		Program.True(RiverDisplayHierarchy.Width(2, 0) >= 2.1f, "干涸河床保留其年均等级的符号宽度");
		Program.True(RiverDisplayHierarchy.Width(3, double.NaN) >= 3, "旧地图按等级加宽");
	}
}
