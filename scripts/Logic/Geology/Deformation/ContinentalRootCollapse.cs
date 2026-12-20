using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>将同一条过厚山带的超额山根移向周边可承载的地壳。按相邻格逐圈扩展，直到体积全部落地。</summary>
internal static class ContinentalRootCollapse
{
	internal static void Redistribute(Ball ball, ContinentalCrustColumn[] material, double[] areas,
		int[] donors, double normalKm, double yieldKm, CancellationToken cancellation)
	{
		int[] visited = null;
		var region = new List<int>();
		const double toleranceKm = 1e-7;
		// 山根失稳后的接收区先恢复正常壳厚，只承担较小的剩余山根，物质才能越过已增厚的山麓。
		double forelandThicknessKm = normalKm + .25 * yieldKm;
		for (int seed = 0; seed < material.Length; seed++)
		{
			if ((seed & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (Surplus(seed) <= toleranceKm * areas[seed]) continue;
			visited ??= new int[material.Length];
			int stamp = seed + 1;
			region.Clear();
			Visit(seed);
			double released = 0, largest = 0;
			int origin = seed;
			for (int i = 0; i < region.Count; i++)
			{
				if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
				int cell = region[i];
				double mobile = Math.Max(0, Surplus(cell));
				if (mobile > largest) (largest, origin) = (mobile, cell);
				released += mobile;
				material[cell] = material[cell] with { VolumeKm3 = material[cell].VolumeKm3 - mobile };
				foreach (int other in ball.CellNeighbors[cell])
					if (visited[other] != stamp && Capacity(other) <= toleranceKm * areas[other]) Visit(other);
			}

			// One frontier per connected belt. Fill this ring in proportion to local accommodation.
			int first = 0;
			while (released > 0)
			{
				cancellation.ThrowIfCancellationRequested();
				int end = region.Count;
				double room = 0;
				for (int i = first; i < end; i++)
				foreach (int other in ball.CellNeighbors[region[i]])
				{
					if (visited[other] == stamp) continue;
					Visit(other);
					room += Capacity(other);
				}
				if (region.Count == end)
					throw new InvalidOperationException("陆壳展宽超过全图可承载体积。");
				double distributed = Math.Min(released, room);
				double fraction = room > 0 ? distributed / room : 0;
				for (int i = end; i < region.Count; i++)
				{
					int cell = region[i];
					double incoming = Capacity(cell) * fraction;
					if (incoming == 0) continue;
					var old = material[cell];
					if (old.VolumeKm3 < incoming) donors[cell] = donors[origin];
					int province = old.VolumeKm3 < incoming ? material[origin].ProvinceId : old.ProvinceId;
					material[cell] = old with { AreaKm2 = Math.Min(areas[cell], old.AreaKm2 + incoming / normalKm),
						VolumeKm3 = old.VolumeKm3 + incoming, ProvinceId = province };
				}
				released -= distributed;
				first = end;
			}

			void Visit(int cell)
			{
				visited[cell] = stamp;
				region.Add(cell);
			}
		}

		double Surplus(int cell) => material[cell].VolumeKm3 - normalKm * material[cell].AreaKm2 - yieldKm * areas[cell];
		double Capacity(int cell) => Math.Max(0, forelandThicknessKm * areas[cell] - material[cell].VolumeKm3);
	}
}
