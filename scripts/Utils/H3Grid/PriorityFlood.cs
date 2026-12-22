using System;
using System.Collections.Generic;
using World.H3Grid;

namespace World.Utils;

/// <summary>从指定源格按值从小到大扩展。可在同一网格上重复填洼，复用访问标记与优先队列。</summary>
internal sealed class PriorityFlood(Ball ball)
{
	readonly bool[] _visited = new bool[ball.CellIds.Length];
	readonly PriorityQueue<int, float> _queue = new();

	/// <summary>就地提高低于或等于前驱的格。提供顺序缓冲时记录包括源格在内的全部出队顺序。</summary>
	internal int Fill(float[] values, float threshold, float step, bool[] additionalSeeds = null, Span<int> order = default)
	{
		int n = _visited.Length;
		if (values.Length != n || additionalSeeds != null && additionalSeeds.Length != n || !order.IsEmpty && order.Length < n)
			throw new ArgumentException("输入列和顺序缓冲必须覆盖整个网格");
		_queue.Clear();
		for (int i = 0; i < n; i++)
			_visited[i] = values[i] <= threshold || additionalSeeds?[i] == true;

		for (int i = 0; i < n; i++)
		{
			// 只求填洼面时，内部源格不会扩展到新格，无须入队。
			if (!_visited[i] || order.IsEmpty && !BordersUnvisited(i)) continue;
			_queue.Enqueue(i, values[i]);
		}

		int count = 0;
		while (_queue.TryDequeue(out int cell, out float value))
		{
			if (!order.IsEmpty) order[count] = cell;
			count++;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (_visited[neighbor]) continue;
				_visited[neighbor] = true;
				if (values[neighbor] <= value) values[neighbor] = value + step;
				_queue.Enqueue(neighbor, values[neighbor]);
			}
		}
		return count;
	}

	bool BordersUnvisited(int cell)
	{
		foreach (int neighbor in ball.CellNeighbors[cell])
			if (!_visited[neighbor]) return true;
		return false;
	}
}
