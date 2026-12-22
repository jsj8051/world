using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;
using World.Utils.H3;

namespace World.Tests;

internal static class GridComputationTests
{
	internal static void SphericalSmoothingUsesNormalizedLocalWeights()
	{
		var ball = new Ball(0, 2);
		var values = Enumerable.Repeat(1f, ball.CellIds.Length).ToArray();
		float[] Smooth(int hops) => SphericalGaussian.Smooth(values, ball.CellDirs, ball.CellNeighbors,
			6371, 1500, hops, default);
		Program.True(Smooth(2).All(value => Math.Abs(value - 1) < 1e-6), "截断后常量场应保持不变");
		Array.Clear(values);
		values[0] = 1;
		Program.True(Smooth(0).SequenceEqual(values), "零半径应保留原值");
		var result = Smooth(1);
		for (int i = 1; i < result.Length; i++)
			Program.True(ball.CellNeighbors[0].Contains(i) ? result[i] > 0 && result[i] < result[0] : result[i] == 0,
				"一跳平滑应仅影响直接邻居，且中心权重最高");
	}

	internal static void DownhillNeighborRequiresStrictDescent()
	{
		var ball = new Ball(0, 2);
		var values = new float[ball.CellIds.Length];
		int a = ball.CellNeighbors[0].Min(), b = ball.CellNeighbors[0].Max();
		Program.True(GridConnectivity.LowestDownhillNeighbor(ball, values, 0) == -1, "平地没有严格下坡");
		values[a] = values[b] = -1;
		Program.True(GridConnectivity.LowestDownhillNeighbor(ball, values, 0) == a, "最低值相同时按格号决定");
		values[b] = -2;
		Program.True(GridConnectivity.LowestDownhillNeighbor(ball, values, 0) == b, "更低的邻格优先");
	}

	internal static void QuantilesRespectSelectionAndStride()
	{
		var sample = new QuantileSample(8);
		float[] values = [9, 80, 3, 70, 5, 60, 1, 50];
		sample.Collect(values, limit: 4);
		Program.True(sample.Range(0, 1) == (1f, 9f) && sample.At(0.5) == 5f, "按原序等步长采样后才排序");
		sample.Collect([0, -1, 5, 2, 8, 3], [4, 0, 5, 1, 3, 2], positiveOnly: true, limit: 2);
		Program.True(sample.Range(0, 1) == (2f, 8f), "按指定顺序筛出正值再采样");
		sample.Collect([0, -1], [0, 1], positiveOnly: true);
		Program.True(sample.At(0.5) == 0f, "空样本不得沿用上轮数据");
	}

	internal static void PartitionHopsMatchIndependentSearches()
	{
		var ball = new Ball(1, 2);
		var random = new Random(283);
		foreach (var density in new[] { 0, 1, 12, 50, 84, 99, 100 })
		{
			var labels = ball.CellIds.Select((_, i) => random.Next(100) < density ? i : -2).ToArray();
			var expected = GridConnectivity.NearestSources(ball, i => labels[i]);
			var toOutside = GridConnectivity.HopsFrom(ball, i => labels[i] < 0);
			var actual = GridConnectivity.PartitionHops(ball, labels);
			Program.True(actual.ToInside.SequenceEqual(expected.Hops) && actual.ToOutside.SequenceEqual(toOutside)
				&& actual.NearestLabel.SequenceEqual(expected.Labels), $"双向传播必须保留两侧的距离和等距源序，覆盖率 {density}%");
		}
	}

	internal static void NearestSourcesPreserveLabelsAndTieOrder()
	{
		var ball = new Ball(0, 2);
		var empty = GridConnectivity.NearestSources(ball, _ => -1);
		Program.True(empty.Labels.All(i => i == -1) && empty.Hops.All(i => i == -1), "没有源格时保留缺失标志");
		int a = ball.CellNeighbors[0].Min(), b = ball.CellNeighbors[0].Max();
		var both = GridConnectivity.NearestSources(ball, i => i == a ? 93 : i == b ? 17 : -1);
		Program.True(both.Labels[0] == 93 && both.Hops[0] == 1, "等距时按源格顺序决定标签，不能按标签大小排序");
		var fromA = GridConnectivity.HopsFrom(ball, i => i == a);
		var fromB = GridConnectivity.HopsFrom(ball, i => i == b);
		for (int i = 0; i < ball.CellIds.Length; i++)
			Program.True(both.Hops[i] == Math.Min(fromA[i], fromB[i]) && both.Labels[i] == (fromA[i] <= fromB[i] ? 93 : 17),
				"最近源标签须与最短跳数来自同一源格");
	}

	internal static void RangesCoverOnce()
	{
		foreach (int size in new[] { 0, 1, 16, 17, 32, 113 })
		{
			var visits = new int[size];
			BackgroundParallelism.ForRanges(size, 16, default, (start, end) =>
			{
				Program.True(start < end && end - start <= 16, "区间长度越界");
				for (int i = start; i < end; i++) Interlocked.Increment(ref visits[i]);
			});
			Program.True(visits.All(count => count == 1), "分块漏算或重复计算");
		}

		var cancelled = new CancellationToken(canceled: true);
		try
		{
			BackgroundParallelism.ForRanges(1, 16, cancelled, (_, _) => throw new Exception("已取消的工作仍在执行"));
			throw new Exception("未响应取消");
		}
		catch (OperationCanceledException error) when (error.CancellationToken == cancelled) { }
	}

	internal static void ImportedGeometry()
	{
		const int res = 4;
		ulong[] cells = H3.GetRes0Cells().SelectMany(id => H3.CellToChildren(id, res)).Reverse().ToArray();
		var ball = new Ball(res, PlanetGeometry.ProductionRadius, cells);
		Program.True(ball.CellIds.SequenceEqual(cells), "并行构建改变了文件格序");
		var vertices = ball.Vertices.Ids;
		Program.True(vertices.Length == 2 * cells.Length - 4, "完整球壳顶点数不符");
		for (int i = 1; i < vertices.Length; i++)
			Program.True(vertices[i - 1] < vertices[i], "顶点编号未严格递增");

		int[] boundaries = [0, 4095, 4096, 65535, 65536, 131071, 131072, cells.Length - 1];
		foreach (var index in boundaries.Concat(H3.GetPentagons(res).Select(ball.CellIndexOf)))
		{
			ulong cell = cells[index];
			var center = CoordUtil.LatLngToSphere(H3.CellToLatLng(cell), ball.Radius);
			Program.True(ball.CellCenters[index] == center && ball.CellDirs[index] == center.Normalized(), "格心或方向错位");
			var neighbors = H3.GridDisk(cell, 1).Where(id => id != cell).Order();
			Program.True(ball.CellNeighbors[index].Select(i => cells[i]).SequenceEqual(neighbors), "邻接关系或格号排序错误");
			foreach (ulong vertex in H3.CellToVertexes(cell))
			{
				var expected = CoordUtil.LatLngToSphere(H3.VertexToLatLng(vertex), ball.Radius);
				Program.True(ball.Vertices.PositionOf(vertex) == expected, "顶点反查或坐标错误");
			}
		}
	}

	internal static void BlurMatchesSequentialPasses()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var original = ball.CellDirs.Select(v => v.X + 2f * v.Z).ToArray();
		foreach (var (passes, weight) in new[] { (0, 0.5f), (1, 1.5f), (2, 0.7f), (5, FieldBlurOps.NeighborMeanWeight) })
		{
			float[] actual = (float[])original.Clone();
			FieldBlurOps.Blur(ball, actual, weight, passes);
			var expected = original;
			float w = Math.Min(weight, 1f);
			for (int pass = 0; pass < passes; pass++)
			{
				var next = new float[expected.Length];
				for (int i = 0; i < next.Length; i++)
				{
					var neighbors = ball.CellNeighbors[i];
					float sum = 0f;
					foreach (int j in neighbors) sum += expected[j];
					next[i] = (1f - w) * expected[i] + w * (sum / neighbors.Length);
				}
				expected = next;
			}
			Program.True(actual.SequenceEqual(expected), $"第 {passes} 遍平滑结果与逐格参考值不符");
		}
	}
}
