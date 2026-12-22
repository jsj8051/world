using System;
using World.H3Grid;

namespace World.Utils;

/// <summary>球壳邻接图上的连通分量和多源最短跳数。按格序入队，等距时保留最先到达的源。</summary>
public static class GridConnectivity
{
	/// <summary>取严格低于当前格的最低邻格。同值时选格号较小者，没有下坡则返回 -1。</summary>
	internal static int LowestDownhillNeighbor(Ball ball, ReadOnlySpan<float> values, int cell)
	{
		int best = -1;
		float lowest = values[cell];
		foreach (int neighbor in ball.CellNeighbors[cell])
		{
			float value = values[neighbor];
			if (value < lowest || (value == lowest && neighbor < best))
			{
				lowest = value;
				best = neighbor;
			}
		}
		return best;
	}

	/// <summary>
	/// 连通分量编号：<paramref name="isSource"/> 为真且互相连通的格算同一片，逐片给一个自 0 起的号。
	/// 例：陆块 = <c>Components(ball, i =&gt; land[i])</c>（海格 = −1）；
	///     按类别切片 = <c>Components(ball, i =&gt; classOfCell[i] == cls)</c>。
	/// </summary>
	/// <returns><c>id</c>：逐格分量号（非该片 = −1）；<c>count</c>：分量数。</returns>
	public static (int[] id, int count) Components(Ball ball, Func<int, bool> isSource)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (isSource == null) throw new ArgumentNullException(nameof(isSource));
		int n = ball.CellDirs.Length;

		var id = new int[n];
		Array.Fill(id, -1);
		var neighbors = ball.CellNeighbors;
		int count = 0;
		var queue = new int[n];
		for (int seed = 0; seed < n; seed++)
		{
			if (id[seed] >= 0 || !isSource(seed)) continue;
			id[seed] = count;
			int tail = 1;
			queue[0] = seed;
			for (int head = 0; head < tail; head++)
			{
				int i = queue[head];
				foreach (int j in neighbors[i])
				{
					if (id[j] >= 0 || !isSource(j)) continue;
					id[j] = count;
					queue[tail++] = j;
				}
			}
			count++;
		}
		return (id, count);
	}

	/// <summary>非负标签划定内部。由边界同时向两侧传播跳数，外部保留最近内部格的标签。</summary>
	internal static (int[] ToInside, int[] ToOutside, int[] NearestLabel) PartitionHops(Ball ball, int[] labels)
	{
		int n = ball.CellNeighbors.Length;
		if (labels.Length != n) throw new ArgumentException("标签数量与格数不一致", nameof(labels));
		var toInside = new int[n];
		var toOutside = new int[n];
		var nearest = (int[])labels.Clone();
		var queue = new int[n];
		int tail = 0;
		// 内部格按原始格序播种，外部等距格的选择与全源 BFS 一致。
		for (int i = 0; i < n; i++)
		{
			if (labels[i] < 0) continue;
			foreach (int j in ball.CellNeighbors[i])
			{
				if (labels[j] >= 0) continue;
				if (toOutside[i] == 0)
				{
					toOutside[i] = 1;
					queue[tail++] = i;
				}
				if (toInside[j] != 0) continue;
				toInside[j] = 1;
				nearest[j] = labels[i];
				queue[tail++] = j;
			}
		}
		for (int head = 0; head < tail; head++)
		{
			int i = queue[head];
			bool inside = labels[i] >= 0;
			var distance = inside ? toOutside : toInside;
			foreach (int j in ball.CellNeighbors[i])
			{
				if (distance[j] != 0 || (labels[j] >= 0) != inside) continue;
				distance[j] = distance[i] + 1;
				if (!inside) nearest[j] = nearest[i];
				queue[tail++] = j;
			}
		}
		// 无边界的分量到另一侧不可达。
		if (tail < n)
			for (int i = 0; i < n; i++)
			{
				if (toInside[i] != 0 || toOutside[i] != 0) continue;
				if (labels[i] >= 0) toOutside[i] = -1;
				else toInside[i] = nearest[i] = -1;
			}
		return (toInside, toOutside, nearest);
	}

	/// <summary>无源或不可达时距离为 -1。</summary>
	public static int[] HopsFrom(Ball ball, Func<int, bool> source)
	{
		ArgumentNullException.ThrowIfNull(source);
		return Propagate(ball, i => source(i) ? i : -1, null);
	}

	/// <summary>非负标签标记源格。标签与距离沿同一条最短路径传播。</summary>
	internal static (int[] Labels, int[] Hops) NearestSources(Ball ball, Func<int, int> sourceLabel)
	{
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(sourceLabel);
		var labels = new int[ball.CellDirs.Length];
		var hops = Propagate(ball, sourceLabel, labels);
		return (labels, hops);
	}

	static int[] Propagate(Ball ball, Func<int, int> sourceLabel, int[] labels)
	{
		ArgumentNullException.ThrowIfNull(ball);
		var distance = new int[ball.CellDirs.Length];
		Array.Fill(distance, -1);
		var queue = new int[distance.Length];
		int tail = 0;
		for (int i = 0; i < distance.Length; i++)
		{
			int label = sourceLabel(i);
			if (labels != null) labels[i] = label < 0 ? -1 : label;
			if (label < 0) continue;
			distance[i] = 0;
			queue[tail++] = i;
		}
		for (int head = 0; head < tail; head++)
		{
			int cell = queue[head];
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (distance[neighbor] >= 0) continue;
				distance[neighbor] = distance[cell] + 1;
				if (labels != null) labels[neighbor] = labels[cell];
				queue[tail++] = neighbor;
			}
		}
		return distance;
	}
}
