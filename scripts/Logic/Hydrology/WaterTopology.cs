using System;
using System.Collections.Generic;
using World.Utils;

namespace World.Logic;

/// <summary>记录河系、湖泊、海洋及内流终点的连接。</summary>
public sealed class WaterTopology
{
	internal WaterTopology() { }

	/// <summary>水体节点类型。</summary>
	public enum BodyKind { River, Lake, Ocean, EndorheicSink }

	public int NodeCount => KindOf.Length;
	/// <summary>节点类型（int 化 BodyKind）。</summary>
	public ReadOnlyColumn<int> KindOf { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>节点引用：River = 出口格；Lake = 湖下标；Ocean = −1；EndorheicSink = 流域号。</summary>
	public ReadOnlyColumn<int> RefOf { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>出边目标节点（−1 = 终端：海洋 / 封闭湖 / 内流洼地）。</summary>
	public ReadOnlyColumn<int> Next { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>连接发生的格（−1 = 无出边）——可追溯性事实。</summary>
	public ReadOnlyColumn<int> ViaCell { get; internal init; } = ReadOnlyColumn<int>.Empty;

	/// <summary>河流格 → 所属河系节点（非河流格 = −1）。</summary>
	public ReadOnlyColumn<int> NodeOfRiverCell { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>湖下标 → 湖泊节点。</summary>
	public ReadOnlyColumn<int> NodeOfLake { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>海洋节点（单一；为 −1 表示本世界没有节点）。</summary>
	public int OceanNode { get; internal init; } = -1;

	public int RiverCount { get; internal init; }
	public int LakeNodeCount { get; internal init; }
	public int SinkCount { get; internal init; }

	/// <summary>出口格号序决定河系编号，海洋和内流终点按首次连接顺序分配。</summary>
	internal static WaterTopology Build(RiverNetwork rivers, RiverGraph graph, BasinGraph basins,
		ReadOnlySpan<int> upstreamFirst)
	{
		var kinds = new List<int>();
		var refs = new List<int>();
		var next = new List<int>();
		var via = new List<int>();
		int AddNode(BodyKind kind, int reference)
		{
			kinds.Add((int)kind);
			refs.Add(reference);
			next.Add(-1);
			via.Add(-1);
			return kinds.Count - 1;
		}

		var riverNodes = new int[rivers.IsRiver.Length];
		Array.Fill(riverNodes, -1);
		foreach (int outlet in graph.Outlets)
			riverNodes[outlet] = AddNode(BodyKind.River, outlet);

		// 从河口逆流传播河系编号。严格下降的河床保证下游已经编号。
		for (int k = upstreamFirst.Length - 1; k >= 0; k--)
		{
			int cell = upstreamFirst[k];
			int downstream = graph.DownstreamRiver[cell];
			if (downstream >= 0) riverNodes[cell] = riverNodes[downstream];
		}

		int oceanNode = -1;
		int Ocean()
		{
			if (oceanNode < 0) oceanNode = AddNode(BodyKind.Ocean, -1);
			return oceanNode;
		}

		var sinks = new Dictionary<int, int>();
		foreach (int outlet in graph.Outlets)
		{
			int node = riverNodes[outlet];
			int basin = basins.BasinId[outlet];
			int terminal = basins.Outlet[basin];
			if (basins.TerminatesAtOcean[outlet])
			{
				next[node] = Ocean();
				via[node] = rivers.Downstream[terminal];
			}
			else
			{
				if (!sinks.TryGetValue(basin, out int sink))
				{
					sink = AddNode(BodyKind.EndorheicSink, basin);
					sinks.Add(basin, sink);
				}
				next[node] = sink;
				via[node] = terminal;
			}
		}

		return new WaterTopology
		{
			KindOf = ReadOnlyColumn.Own(kinds.ToArray()),
			RefOf = ReadOnlyColumn.Own(refs.ToArray()),
			Next = ReadOnlyColumn.Own(next.ToArray()),
			ViaCell = ReadOnlyColumn.Own(via.ToArray()),
			NodeOfRiverCell = ReadOnlyColumn.Own(riverNodes),
			OceanNode = oceanNode,
			RiverCount = graph.OutletCount,
			SinkCount = sinks.Count,
		};
	}
}
