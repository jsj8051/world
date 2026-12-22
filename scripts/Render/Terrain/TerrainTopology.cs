using System;
using System.Threading;
using Godot;
using World.H3Grid;

namespace World.Render;

/// <summary>单独构造连续地表的格心三角网，与显示节点和地貌属性无关。</summary>
internal static class TerrainTopology
{
	// H3 的六边形和五边形均为三格共角。仅在最小下标处按升序枚举一次。
	internal static int[] Triangulate(Ball ball, CancellationToken cancellation = default)
	{
		var indices = new int[3 * ball.Vertices.Count];
		int cursor = 0;
		for (int i = 0; i < ball.CellNeighbors.Length; i++)
		{
			if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			var neighbors = ball.CellNeighbors[i];
			foreach (int j in neighbors)
			{
				if (j <= i) continue;
				foreach (int k in neighbors)
				{
					if (k <= j || ball.CellNeighbors[j].AsSpan().IndexOf(k) < 0) continue;
					Vector3 a = ball.CellDirs[i];
					bool clockwise = (ball.CellDirs[j] - a).Cross(ball.CellDirs[k] - a).Dot(a) < 0;
					indices[cursor++] = i;
					indices[cursor++] = clockwise ? j : k;
					indices[cursor++] = clockwise ? k : j;
				}
			}
		}
		if (cursor != indices.Length) throw new InvalidOperationException("格心三角网未覆盖全部球面顶点。");
		return indices;
	}
}
