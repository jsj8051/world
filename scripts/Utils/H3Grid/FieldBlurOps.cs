using System;
using World.H3Grid;          // Ball（H3 球壳数据层）

namespace World.Utils;

/// <summary>
/// 逐格标量场的图平滑：每遍把每格拉向「自身与邻居的加权混合」（<c>u ← (1−w)·自身 + w·邻居均值</c>）。
/// 加权而非纯邻域平均，才保得住极值：纯平均会把孤峰削掉大半。
/// 无邻居的格（不应出现）原样保留；ping-pong 双缓冲 ⇒ 与线程调度无关，逐位确定性。
/// </summary>
public static class FieldBlurOps
{
	/// <summary>「自身 + 邻居取平均」的混合权重 ≈ 6/7 —— 球面网格上九成以上的格是 6 邻居，
	/// 取它即等价于「自身与 6 个邻居做算术平均」（最常用的那档平滑）。</summary>
	public const float NeighborMeanWeight = 6f / 7f;

	/// <summary>从同一份输入计算单格的平滑值，适合仅对部分格点求值。</summary>
	internal static float Blend(float[] field, int cell, ReadOnlyRow<int> neighbors, float weight)
	{
		if (neighbors.Length == 0 || !(weight > 0f)) return field[cell];
		weight = Math.Min(1f, weight);
		float sum = 0f;
		foreach (int neighbor in neighbors) sum += field[neighbor];
		return (1f - weight) * field[cell] + weight * (sum / neighbors.Length);
	}

	/// <summary>就地平滑 <paramref name="field"/>（<paramref name="weight"/> ≤ 0 或 <paramref name="passes"/> ≤ 0 ⇒ 原样返回）。</summary>
	/// <param name="field">逐格场（就地改写）。</param>
	/// <param name="weight">自身→邻居的混合权重 ∈ (0,1]；越大越平（1 = 完全取邻居均值）。</param>
	/// <param name="passes">平滑遍数（≥ 1）。</param>
	public static void Blur(Ball ball, float[] field, float weight, int passes)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (field == null) throw new ArgumentNullException(nameof(field));
		if (!(weight > 0f) || passes <= 0) return;

		int n = field.Length;
		var neighbors = ball.CellNeighbors;
		var source = field;
		var destination = new float[n];
		for (int p = 0; p < passes; p++)
		{
			BackgroundParallelism.ForRanges(n, 8192, default, (start, end) =>
			{
				for (int i = start; i < end; i++)
					destination[i] = Blend(source, i, neighbors[i], weight);
			});
			(source, destination) = (destination, source);
		}
		if (source != field) Array.Copy(source, field, n);
	}
}
