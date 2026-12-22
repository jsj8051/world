using System;
using System.Collections.Generic;

namespace World.Logic;

/// <summary>按终止陆格划分流域。编号按首次遇到的格序确定。</summary>
internal sealed record BasinPartition(int[] BasinId, int[] Outlet, int[] Kind)
{
	internal int BasinCount => Outlet.Length;

	internal static BasinPartition Build(ReadOnlySpan<bool> land, ReadOnlySpan<int> downstream)
	{
		if (land.Length != downstream.Length) throw new ArgumentException("陆海掩码与流向必须等长");

		const int visiting = -2;
		var basinId = new int[land.Length];
		Array.Fill(basinId, -1);
		var outlets = new List<int>();
		var kinds = new List<int>();
		var path = new List<int>();
		for (int start = 0; start < land.Length; start++)
		{
			if (!land[start] || basinId[start] >= 0) continue;
			path.Clear();
			int cell = start;
			while (basinId[cell] < 0)
			{
				if (basinId[cell] == visiting)
					throw new ArgumentException("流域下游链存在环路", nameof(downstream));
				basinId[cell] = visiting;
				path.Add(cell);
				int next = downstream[cell];
				if (next < 0 || !land[next])
				{
					basinId[cell] = outlets.Count;
					outlets.Add(cell);
					kinds.Add((int)(next < 0 ? BasinGraph.BasinKind.Endorheic : BasinGraph.BasinKind.Ocean));
					break;
				}
				cell = next;
			}
			// 汇入已编号的河道时，整条支流沿用同一个编号。
			int id = basinId[cell];
			foreach (int member in path) basinId[member] = id;
		}
		return new BasinPartition(basinId, outlets.ToArray(), kinds.ToArray());
	}
}
