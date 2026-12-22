using System;
using System.Threading;
using Godot;

namespace World.Utils;

/// <summary>球面邻接图上的高斯平滑。复用一行的队列和权重，不保存整张稀疏矩阵。</summary>
internal static class SphericalGaussian
{
	internal static float[] Smooth(float[] source, ReadOnlyColumn<Vector3> directions, ReadOnlyColumn<ReadOnlyRow<int>> neighbors, float radius,
		float sigma, int maxHops, CancellationToken token)
	{
		int n = source.Length;
		if (directions.Length != n || neighbors.Length != n)
			throw new ArgumentException("格心、邻接和源场必须等长");
		ArgumentOutOfRangeException.ThrowIfNegative(maxHops);
		if (!(sigma > 0)) throw new ArgumentOutOfRangeException(nameof(sigma));
		if (!(radius > 0)) throw new ArgumentOutOfRangeException(nameof(radius));

		var result = new float[n];
		var weights = new float[n];
		var stamp = new int[n];
		var hops = new int[n];
		var queue = new int[n];

		for (int i = 0; i < n; i++)
		{
			token.ThrowIfCancellationRequested();
			int mark = i + 1;
			int head = 0, tail = 0;
			queue[tail++] = i;
			stamp[i] = mark;
			hops[i] = 0;

			double sum = 0;
			while (head < tail)
			{
				int cell = queue[head++];
				float d = hops[cell] == 0
					? 0f
					: CoordUtil.ArcLength(directions[i], directions[cell], radius);
				double w = Math.Exp(-0.5 * (d / sigma) * (d / sigma));
				weights[head - 1] = (float)w;
				sum += w;

				if (hops[cell] >= maxHops) continue;
				foreach (int nb in neighbors[cell])
				{
					if (stamp[nb] == mark) continue;
					stamp[nb] = mark;
					hops[nb] = hops[cell] + 1;
					queue[tail++] = nb;
				}
			}

			// 边界截断后重新归一化，保持常量场的值。
			float value = 0;
			for (int k = 0; k < tail; k++)
				value += (float)(weights[k] / sum) * source[queue[k]];
			result[i] = value;
		}
		return result;
	}
}
