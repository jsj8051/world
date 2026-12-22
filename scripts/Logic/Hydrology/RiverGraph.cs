using System;
using System.Collections.Generic;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>河流有向图。汇流点保留主支来向，供整支分级和汇流切线共用。</summary>
public sealed class RiverGraph
{
	internal RiverGraph() { }

	/// <summary>河流节点类型。</summary>
	public enum RiverNodeKind { Outlet, Source, Confluence, Trunk, Tributary }

	/// <summary>下一河流格（沿 flow 路径；−1 = 出口：入海或内流洼地）。</summary>
	public ReadOnlyColumn<int> DownstreamRiver { get; internal init; } = ReadOnlyColumn<int>.Empty;
	public ReadOnlyColumn<int> MainInflow { get; internal init; }
	/// <summary>汇入本格的河流格数（≥2 = 汇流点）。</summary>
	public ReadOnlyColumn<int> UpstreamCount { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>逐格节点类型（非河流格 = −1，RiverNodeKind 序见上）。</summary>
	public ReadOnlyColumn<int> NodeKind { get; internal init; } = ReadOnlyColumn<int>.Empty;

	public int RiverCellCount { get; internal init; }
	public int SourceCount => Sources.Count;
	public int ConfluenceCount { get; internal init; }
	public int OutletCount => Outlets.Count;
	/// <summary>河源格（无上游河流格；孤立河——单格河——既是源也是出口，仍在此列表）。</summary>
	public ReadOnlyColumn<int> Sources { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>出口格（终止于海或内流洼地）。</summary>
	public ReadOnlyColumn<int> Outlets { get; internal init; } = ReadOnlyColumn<int>.Empty;

	/// <summary>按最终河床的上游顺序构建河流拓扑，河源和出口保持格号顺序。</summary>
	internal static RiverGraph Build(Ball ball, RiverNetwork rivers, ReadOnlySpan<int> upstreamFirst)
	{
		int n = ball.CellDirs.Length;
		int riverCellCount = 0, confluenceCount = 0;
		var isRiver = rivers.IsRiver;
		var down = rivers.Downstream;

		var downstreamRiver = new int[n];
		var upstreamCount = new int[n];
		var nodeKind = new int[n];
		Array.Fill(downstreamRiver, -1);
		Array.Fill(nodeKind, -1);

		var mainInflow = new int[n];
		Array.Fill(mainInflow, -1);
		var outlets = new List<int>();
		for (int i = 0; i < n; i++)
		{
			if (!isRiver[i]) continue;
			riverCellCount++;
			int j = down[i];
			if (j < 0 || !isRiver[j]) outlets.Add(i);
			else
			{
				downstreamRiver[i] = j;
				upstreamCount[j]++;
			}
		}

		// 从源头向下游传递最长连续河长。长度相同时先按流量，再按稳定格号。
		var length = new double[n];
		foreach (int i in upstreamFirst)
		{
			int j = downstreamRiver[i];
			if (j < 0) continue;
			double reach = length[i] + SpatialScale.DistanceKm(ball.CellDirs[i], ball.CellDirs[j]);
			int other = mainInflow[j];
			if (other < 0 || reach > length[j] || (reach == length[j] &&
				(rivers.DischargeM3s(i), -i).CompareTo((rivers.DischargeM3s(other), -other)) > 0))
			{
				length[j] = reach;
				mainInflow[j] = i;
			}
		}
		var isTrunk = new bool[n];
		foreach (int outlet in outlets)
			for (int i = outlet; i >= 0; i = mainInflow[i]) isTrunk[i] = true;

		// 节点类型
		//   河源（upstreamCount = 0）先入列表——孤立河（单格河）既是源也是出口，
		//   它仍必须是一条（退化的）河线的起点，否则河线覆盖会漏格；
		//   类型标注优先级：出口 > 河源 > 汇流 > 干流/支流（出口是"河流终止"的关键事实）。
		var sources = new List<int>();
		for (int i = 0; i < n; i++)
		{
			if (!isRiver[i]) continue;
			bool isHead = upstreamCount[i] == 0;
			if (isHead) sources.Add(i);
			var kind = downstreamRiver[i] < 0 ? RiverNodeKind.Outlet
				: isHead ? RiverNodeKind.Source
				: upstreamCount[i] >= 2 ? RiverNodeKind.Confluence
				: isTrunk[i] ? RiverNodeKind.Trunk : RiverNodeKind.Tributary;
			nodeKind[i] = (int)kind;
			if (kind == RiverNodeKind.Confluence) confluenceCount++;
		}
		return new RiverGraph
		{
			DownstreamRiver = ReadOnlyColumn.Own(downstreamRiver),
			UpstreamCount = ReadOnlyColumn.Own(upstreamCount),
			NodeKind = ReadOnlyColumn.Own(nodeKind),
			MainInflow = ReadOnlyColumn.Own(mainInflow),
			RiverCellCount = riverCellCount,
			ConfluenceCount = confluenceCount,
			Sources = ReadOnlyColumn.Own(sources.ToArray()),
			Outlets = ReadOnlyColumn.Own(outlets.ToArray()),
		};
	}
}
