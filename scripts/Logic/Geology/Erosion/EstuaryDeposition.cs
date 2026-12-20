using System;
using World.H3Grid;

namespace World.Logic;

/// <summary>河口悬沙在相邻海床沉降。以本遍开始时的水深计算份额，多个河口可以汇入同一海格。</summary>
internal sealed class EstuaryDeposition(Ball ball, double[] areasKm2)
{
	// 近岸输沙的特征距离和水深权重饱和值。保留河口沉积，避免用海沟深度吸走全部泥沙。
	const double TransportLengthKm = 100;
	const double DepthScaleM = 100;

	internal void Distribute(int mouth, double volumeKm3, float[] heightM, float seaLevelM,
		Action<int, double> deposit)
	{
		var neighbors = ball.CellNeighbors[mouth];
		Span<double> weights = stackalloc double[neighbors.Length];
		double total = areasKm2[mouth];
		for (int i = 0; i < neighbors.Length; i++)
		{
			int other = neighbors[i];
			double depth = seaLevelM - heightM[other];
			if (depth <= 0)
			{
				weights[i] = 0;
				continue;
			}
			double distance = SpatialScale.DistanceKm(ball.CellDirs[mouth], ball.CellDirs[other]);
			weights[i] = areasKm2[other] * Math.Exp(-distance / TransportLengthKm) * depth / (depth + DepthScaleM);
			total += weights[i];
		}
		double remaining = volumeKm3;
		for (int i = 0; i < neighbors.Length; i++)
		{
			if (weights[i] <= 0) continue;
			double share = volumeKm3 * (weights[i] / total);
			deposit(neighbors[i], share);
			remaining -= share;
		}
		deposit(mouth, remaining);
	}
}
