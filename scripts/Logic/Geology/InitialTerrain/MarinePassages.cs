using System;
using System.Collections.Generic;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>岸线变化后沿旧海域恢复被岬角截断的海峡，绝不穿过原有陆地。</summary>
internal static class MarinePassages
{
	internal static void Reopen(Ball ball, float[] original, float[] coast, float sea)
	{
		var (basin, count) = GridConnectivity.Components(ball, i => coast[i] <= sea);
		if (count < 2) return;
		var members = new List<int>[count];
		for (int k = 0; k < count; k++) members[k] = new List<int>();
		for (int i = 0; i < basin.Length; i++)
			if (basin[i] >= 0 && original[i] <= sea) members[basin[i]].Add(i);

		var open = new bool[count];
		var parent = new int[coast.Length];
		Array.Fill(parent, -1);
		var queue = new Queue<int>();
		void ExpandFrom(int id)
		{
			open[id] = true;
			foreach (int cell in members[id])
			{
				parent[cell] = cell;
				queue.Enqueue(cell);
			}
		}

		// 海域内部已经连通，从其原海格共同出发，在新出露的陆架上逐跳找通道。
		for (int k = 0; k < count; k++)
		{
			if (open[k]) continue;
			ExpandFrom(k);
			while (queue.TryDequeue(out int cell))
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (original[neighbor] > sea || parent[neighbor] >= 0) continue;
				if (basin[neighbor] < 0)
				{
					parent[neighbor] = cell;
					queue.Enqueue(neighbor);
					continue;
				}
				for (int i = cell; parent[i] != i; i = parent[i]) coast[i] = original[i];
				ExpandFrom(basin[neighbor]);
			}
		}
	}
}
