using System.Collections.Generic;
using World.H3Grid;

namespace World.Tests;

internal sealed class TerrainRegions(Ball ball)
{
	internal IEnumerable<int[]> Components(bool[] mask)
	{
		var seen = new bool[mask.Length];
		for (int seed = 0; seed < mask.Length; seed++)
		{
			if (!mask[seed] || seen[seed]) continue;
			var cells = new List<int> { seed };
			seen[seed] = true;
			for (int i = 0; i < cells.Count; i++)
			foreach (int next in ball.CellNeighbors[cells[i]])
			{
				if (!mask[next] || seen[next]) continue;
				seen[next] = true;
				cells.Add(next);
			}
			yield return cells.ToArray();
		}
	}
}
