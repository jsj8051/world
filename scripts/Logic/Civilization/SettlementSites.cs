using System;
using System.Collections.Generic;
using World.Utils;

namespace World.Logic;

/// <summary>聚落占地与分裂选址。每局的承载场和搜索半径固定，正常推进只会增加已占格。</summary>
internal sealed class SettlementSites(ReadOnlyColumn<ReadOnlyRow<int>> neighbors, float[] capacity, int searchHops)
{
	const float MinimumCellCapacity = 1f;
	enum Occupancy : byte { Vacant, Settled, NoExpansionSite }

	readonly Occupancy[] _occupancy = new Occupancy[capacity.Length];
	readonly HashSet<int> _visited = new();
	readonly Queue<int> _frontier = new();

	internal bool IsHabitable(int cell) => capacity[cell] >= MinimumCellCapacity;

	internal void Occupy(int cell) => _occupancy[cell] = Occupancy.Settled;

	/// <summary>回退会释放格子，先前的无空地结论随之失效。</summary>
	internal void Reset() => Array.Clear(_occupancy);

	/// <summary>穿过已占用和不可居住的格子，在半径内选承载最高的空格，同分取最小格号。</summary>
	internal bool TryFindExpansionSite(int origin, out int target)
	{
		target = -1;
		if (_occupancy[origin] == Occupancy.NoExpansionSite) return false;
		_visited.Clear();
		_frontier.Clear();
		_visited.Add(origin);
		_frontier.Enqueue(origin);
		for (int hop = 0; hop < searchHops && _frontier.Count > 0; hop++)
		{
			for (int remaining = _frontier.Count; remaining > 0; remaining--)
			{
				int cell = _frontier.Dequeue();
				foreach (int neighbor in neighbors[cell])
				{
					if (!_visited.Add(neighbor)) continue;
					if (hop + 1 < searchHops) _frontier.Enqueue(neighbor);
					if (_occupancy[neighbor] != Occupancy.Vacant || !IsHabitable(neighbor)) continue;
					if (target < 0 || capacity[neighbor] > capacity[target]
						|| (capacity[neighbor] == capacity[target] && neighbor < target))
						target = neighbor;
				}
			}
		}
		if (target >= 0) return true;
		_occupancy[origin] = Occupancy.NoExpansionSite;
		return false;
	}
}
