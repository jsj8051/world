using System;
using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>在足迹裁到一格之前，沿连续陆壳分摊本轮缩短产生的山根。已有山根由下地壳流动处理。</summary>
internal static class ContinentalShortening
{
	// 挤压增厚的均方根传播距离（模型尺度，非山脉宽度上限）。
	const double RadiusKm = 200;

	internal static void Distribute(Ball ball, ContinentalCrustColumn[] columns, double[] areas,
		double normalKm, CancellationToken cancellation)
	{
		double spacing = SpatialScale.Of(ball).NeighborCenterKm;
		// 正六边形的面积平均半径平方为 5/36 格距²，来源和接收格各计一次。
		// 每轮向六个邻格各交换 1/8，传播距离平方增加约 3/4 格距²。
		double steps = (RadiusKm * RadiusKm / (spacing * spacing) - 5d / 18) / .75;
		if (steps <= 0) return;
		int passes = (int)Math.Ceiling(steps);
		double share = steps / passes / 8;

		double[] addedKm = NewRootThicknessKm(columns, areas, normalKm, cancellation);
		if (addedKm == null) return;

		// 每一步在同一份壳厚上计算成对通量。每格至多供给六次，每次不超过本轮新增量的 1/8。
		var delta = new double[columns.Length];
		for (int pass = 0; pass < passes; pass++)
		{
			cancellation.ThrowIfCancellationRequested();
			for (int cell = 0; cell < columns.Length; cell++)
			{
				if (addedKm[cell] <= 0) continue;
				double sourceKm = columns[cell].VolumeKm3 / areas[cell];
				foreach (int neighbor in ball.CellNeighbors[cell])
				{
					double gradient = addedKm[cell] - addedKm[neighbor];
					if (gradient <= 0 || columns[neighbor].AreaKm2 < areas[neighbor] * (1 - 1e-8)) continue;
					// 部分覆盖或减薄的格不参与承压，避免将挤压量填入正在张开的裂口。
					double neighborKm = columns[neighbor].VolumeKm3 / areas[neighbor];
					if (neighborKm < normalKm - 1e-7) continue;
					double slope = sourceKm - neighborKm;
					if (slope <= 0) continue;
					double volume = Math.Min(gradient, slope) * Math.Min(areas[cell], areas[neighbor]) * share;
					delta[cell] -= volume;
					delta[neighbor] += volume;
				}
			}
			for (int cell = 0; cell < columns.Length; cell++)
			{
				if (delta[cell] == 0) continue;
				var old = columns[cell];
				columns[cell] = old with { VolumeKm3 = old.VolumeKm3 + delta[cell] };
				addedKm[cell] += delta[cell] / areas[cell];
				delta[cell] = 0;
			}
		}
	}

	static double[] NewRootThicknessKm(ContinentalCrustColumn[] columns, double[] areas,
		double normalKm, CancellationToken cancellation)
	{
		double[] addedKm = null;
		for (int cell = 0; cell < columns.Length; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var column = columns[cell];
			double overlap = column.AreaKm2 - areas[cell];
			if (overlap <= 1e-9 * areas[cell]) continue;
			// 薄壳先恢复正常厚度。超出正常厚度的旧库存不随本轮缩短再次分配。
			double root = column.VolumeKm3 - normalKm * areas[cell];
			if (root <= 0) continue;
			addedKm ??= new double[columns.Length];
			double added = Math.Min(root, normalKm * overlap);
			double previousRootKm = (root - added) / areas[cell];
			addedKm[cell] = added / areas[cell] * ContinentalCompression.DistributedFraction(previousRootKm, normalKm);
		}
		return addedKm;
	}
}
