using System.Collections.Generic;
using World.H3Grid;

namespace World.Tests;

internal sealed class TerrainRegions(Ball ball)
{
	internal IEnumerable<int[]> Components(IReadOnlyList<bool> mask)
	{
		var seen = new bool[mask.Count];
		for (int seed = 0; seed < mask.Count; seed++)
		{
			if (!mask[seed] || seen[seed]) continue;
			var cells = new List<int> { seed };
			seen[seed] = true;
			for (int i = 0; i < cells.Count; i++)
			for (int j = 0; j < ball.CellNeighbors[cells[i]].Length; j++)
			{
				int next = ball.CellNeighbors[cells[i]][j];
				if (!mask[next] || seen[next]) continue;
				seen[next] = true;
				cells.Add(next);
			}
			yield return cells.ToArray();
		}
	}
}
