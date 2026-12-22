using System;
using System.Linq;
using World.H3Grid;
using World.Utils;

namespace World.Tests;

/// <summary>在生产分辨率上量化海陆轮廓。所有距离都沿球面邻接图计算。</summary>
internal static class ContinentalShapeMetrics
{
	internal const string Columns = "narrowLandKm2,inletKm2,landNecks,seaNecks,regionalIslands";
	const int OpeningRadius = 12;
	const int NeckRadius = 3;
	const double MajorAreaKm2 = 1_000_000;

	internal static string Measure(Ball ball, bool[] land, int[] toSea, int[] toLand)
	{
		var area = ball.ExactCellAreasKm2.ToArray();
		var regions = new TerrainRegions(ball);
		double Area(int[] cells) => cells.Sum(i => area[i]);

		// 先去掉岸边若干圈，再将剩余核心扩回同样距离。未覆盖区近似狭长突出部。
		// 另以较小半径统计收缩后被分开的大片区域，同一海域或陆块的首块不计。
		(double narrow, int splits, int islands) MeasureSide(bool[] mask, int[] distance)
		{
			int[] toCore = GridConnectivity.HopsFrom(ball, i => distance[i] > OpeningRadius);
			var (core, count) = GridConnectivity.Components(ball, i => distance[i] > NeckRadius);
			var coreArea = new double[count];
			for (int i = 0; i < core.Length; i++)
				if (core[i] >= 0) coreArea[core[i]] += area[i];

			double narrow = 0;
			int splits = 0, islands = 0;
			foreach (var cells in regions.Components(mask))
			{
				double size = Area(cells);
				if (size < MajorAreaKm2)
				{
					if (size >= 10_000) islands++;
					continue;
				}
				foreach (int i in cells)
					if (toCore[i] < 0 || toCore[i] > OpeningRadius) narrow += area[i];
				int largeCores = cells.Select(i => core[i]).Distinct().Count(id => id >= 0 && coreArea[id] >= 100_000);
				splits += Math.Max(0, largeCores - 1);
			}
			return (narrow, splits, islands);
		}

		var continents = MeasureSide(land, toSea);
		var ocean = MeasureSide(Array.ConvertAll(land, v => !v), toLand);
		return FormattableString.Invariant(
			$"{continents.narrow:F0},{ocean.narrow:F0},{continents.splits},{ocean.splits},{continents.islands}");
	}
}
