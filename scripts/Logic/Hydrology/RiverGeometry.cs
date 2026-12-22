using System.Collections.Generic;
using Godot;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>河源、汇合点和出口之间的唯一河段。</summary>
public sealed class RiverGeometry
{
	public int SourceRes { get; }
	/// <summary>每条线的格序列，上游至下游。</summary>
	public ReadOnlyColumn<ReadOnlyRow<int>> LineCells { get; }
	/// <summary>单位球心方向，渲染时按半径缩放。</summary>
	public ReadOnlyColumn<ReadOnlyRow<Vector3>> Lines { get; }
	/// <summary>每条线终点的末格（汇合点或出口）。</summary>
	public ReadOnlyColumn<int> LineOutlet { get; }

	internal RiverGeometry(int sourceRes, List<ReadOnlyRow<int>> lineCells,
		List<ReadOnlyRow<Vector3>> lines, List<int> lineOutlet)
	{
		SourceRes = sourceRes;
		LineCells = ReadOnlyColumn.Own(lineCells.ToArray());
		Lines = ReadOnlyColumn.Own(lines.ToArray());
		LineOutlet = ReadOnlyColumn.Own(lineOutlet.ToArray());
	}

	/// <summary>新河段仅在汇流点共享端点，不重复存储干流边。</summary>
	internal static RiverGeometry Build(Ball ball, RiverGraph graph, RiverNetwork rivers)
	{
		var dirs = ball.CellDirs;
		int capacity = graph.SourceCount + graph.ConfluenceCount;
		var lineCells = new List<ReadOnlyRow<int>>(capacity);
		var lines = new List<ReadOnlyRow<Vector3>>(capacity);
		var outlets = new List<int>(capacity);
		var cells = new List<int>();
		for (int start = 0; start < dirs.Length; start++)
		{
			if (!rivers.IsRiver[start] || graph.UpstreamCount[start] == 1) continue;
			cells.Clear();
			cells.Add(start);
			int cur = start;
			while (graph.DownstreamRiver[cur] >= 0)
			{
				cur = graph.DownstreamRiver[cur];
				cells.Add(cur);
				if (graph.UpstreamCount[cur] != 1) break;
			}
			var pts = new Vector3[cells.Count];
			for (int k = 0; k < cells.Count; k++) pts[k] = dirs[cells[k]];
			lineCells.Add(new ReadOnlyRow<int>(cells.ToArray()));
			lines.Add(new ReadOnlyRow<Vector3>(pts));
			outlets.Add(cur);
		}
		return new RiverGeometry(ball.Res, lineCells, lines, outlets);
	}
}
