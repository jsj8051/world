using System;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>将陆陆边界本轮的亚格伸展分摊到同侧陆壳。只交换基岩，保留足迹、沉积和历史剥蚀量。</summary>
internal static class ContinentalRiftStrain
{
	// 模型中的伸展带单侧尺度。每步向六邻格各分 1/8，均方传播距离约为 0.75 倍格距平方。
	const double WidthKm = 100;

	internal static void Distribute(Ball ball, SculptingSurfaceState previous, ContinentalCrustColumn[] columns,
		double[] areas, double normalKm, double[] expansion, SculptingCoverage.Opening?[] openings,
		CancellationToken cancellation)
	{
		double spacing = SpatialScale.Of(ball).NeighborCenterKm;
		if (spacing >= WidthKm) return;
		int passes = (int)Math.Ceiling(WidthKm * WidthKm / (.75 * spacing * spacing));
		double[] thinning = null;
		for (int cell = 0; cell < columns.Length; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			if (expansion[cell] <= 1 || !Intact(cell) || !AtBoundary(cell)) continue;
			var column = columns[cell];
			double deficit = normalKm * column.AreaKm2 - column.VolumeKm3;
			if (deficit <= 0) continue;
			// 按拉伸前厚度折算新增缺量，既有的薄壳不参与再分配。
			thinning ??= new double[columns.Length];
			thinning[cell] = Math.Min(deficit, column.VolumeKm3 * (expansion[cell] - 1)) / areas[cell];
		}
		if (thinning == null) return;

		var delta = new double[columns.Length];
		for (int pass = 0; pass < passes; pass++)
		{
			cancellation.ThrowIfCancellationRequested();
			for (int cell = 0; cell < columns.Length; cell++)
			{
				if (thinning[cell] <= 0) continue;
				foreach (int neighbor in ball.CellNeighbors[cell])
				{
					double gradient = thinning[cell] - thinning[neighbor];
					if (gradient <= 0 || previous.PlateOfCell[cell] != previous.PlateOfCell[neighbor] || !Intact(neighbor)) continue;
					// 只从较厚的一侧补给，六个方向合计也不能抽空供给格。
					double support = Thickness(neighbor) - Thickness(cell);
					if (support <= 0) continue;
					double volume = Math.Min(gradient, support) * Math.Min(areas[cell], areas[neighbor]) / 8;
					delta[cell] += volume;
					delta[neighbor] -= volume;
				}
			}
			for (int cell = 0; cell < columns.Length; cell++)
			{
				if (delta[cell] == 0) continue;
				var old = columns[cell];
				columns[cell] = old with { VolumeKm3 = old.VolumeKm3 + delta[cell] };
				thinning[cell] -= delta[cell] / areas[cell];
				delta[cell] = 0;
			}
		}

		double Thickness(int cell) => columns[cell].VolumeKm3 / columns[cell].AreaKm2;
		bool Intact(int cell) => previous.CrustTypes[cell] == CrustType.Continental
			&& !openings[cell].HasValue && columns[cell].AreaKm2 >= areas[cell] * (1 - 1e-8);
		bool AtBoundary(int cell)
		{
			foreach (int neighbor in ball.CellNeighbors[cell])
				if (previous.PlateOfCell[cell] != previous.PlateOfCell[neighbor]
					&& previous.CrustTypes[neighbor] == CrustType.Continental) return true;
			return false;
		}
	}
}
