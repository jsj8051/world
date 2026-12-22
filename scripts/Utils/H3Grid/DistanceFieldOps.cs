using System;
using System.Collections.Generic;
using Godot;                 // 仅 Vector3 结构体（纯值类型）；测试宿主可用
using World.H3Grid;

namespace World.Utils;

/// <summary>
/// 逐格图的真实距离算子：多源 Dijkstra，逐格求到最近源的大圆距离（km）和最近源编号。
///
/// 与 <see cref="GridConnectivity.HopsFrom"/>（跳数 BFS）分工：跳数是拓扑量（随 res 变、系数有偏），
/// 本类给几何量（km，跨 res 同义）。按 km 给的带宽 / 深度剖面 / 衰减尺度必须走本类，不得用跳数 × 常数折算。
///
/// 距离用 <c>double</c> 累加并与堆优先级同精度，只在出口转 <c>float</c>：中途存 <c>float</c> 时，
/// 向下舍入会让「出堆时比 dist 大」的过期判定误伤活结点，使部分格不再向外扩展、距离系统性偏长。
/// </summary>
public static class DistanceFieldOps
{
	/// <summary>带编号的距离场源：同一格可以由不同来源播种，编号用于回查边界侧 / 通道。</summary>
	public readonly record struct Seed(int Cell, int Id, double DistKm = 0.0);

	/// <summary>带编号距离场：逐格最近源的编号（−1 = 够不到）与距离（km；够不到 = <c>capKm</c>）。</summary>
	public readonly record struct SeedField(float[] DistKm, int[] SeedId);

	/// <summary>从布尔分区交界边的中点向各自一侧传播球面距离。全域同值时无交界，返回 null。</summary>
	internal static float[] BoundaryDistanceKm(Ball ball, IReadOnlyList<bool> mask, double capKm)
	{
		var seeds = new List<Seed>();
		for (int cell = 0; cell < mask.Count; cell++)
		{
			double distance = double.PositiveInfinity;
			foreach (int neighbor in ball.CellNeighbors[cell])
				if (mask[cell] != mask[neighbor])
					distance = Math.Min(distance, .5 * SpatialScale.DistanceKm(ball.CellDirs[cell], ball.CellDirs[neighbor]));
			if (double.IsFinite(distance)) seeds.Add(new Seed(cell, cell, distance));
		}
		if (seeds.Count == 0) return null;
		return BuildSeeds(ball, seeds, capKm, (from, to) => mask[from] == mask[to]).DistKm;
	}

	/// <summary>带编号的多源 Dijkstra（球壳入口）。同格多源取更短起始距离，等距取更小编号。</summary>
	public static SeedField BuildSeeds(Ball ball, IReadOnlyList<Seed> seeds, double capKm,
		Func<int, int, bool> passable = null)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		ArgumentNullException.ThrowIfNull(seeds);
		return BuildSeeds(ball.CellDirs.AsSpan(), ball.CellNeighbors.AsSpan(), seeds, capKm, passable);
	}

	/// <summary>
	/// 带编号的多源 Dijkstra 内核：只依赖格心方向与邻接表（不依赖 H3，可单测）。
	/// 超出 <c>capKm</c> 或与所有源不连通的格：<c>DistKm = capKm</c>、<c>SeedId = −1</c>。
	/// 同距离保持先到者（扫描顺序确定）；同格多源按起始距离、再按编号取小。
	/// </summary>
	public static SeedField BuildSeeds(Vector3[] dirs, int[][] neighbors, IReadOnlyList<Seed> seeds,
		double capKm, Func<int, int, bool> passable = null)
	{
		if (dirs == null) throw new ArgumentNullException(nameof(dirs));
		if (neighbors == null) throw new ArgumentNullException(nameof(neighbors));
		if (seeds == null) throw new ArgumentNullException(nameof(seeds));
		return BuildSeeds(dirs.AsSpan(), Array.ConvertAll(neighbors, row => new ReadOnlyRow<int>(row)).AsSpan(),
			seeds, capKm, passable);
	}

	static SeedField BuildSeeds(ReadOnlySpan<Vector3> dirs, ReadOnlySpan<ReadOnlyRow<int>> neighbors,
		IReadOnlyList<Seed> seeds, double capKm, Func<int, int, bool> passable)
	{
		if (neighbors.Length != dirs.Length)
			throw new ArgumentException($"邻接表长度 {neighbors.Length} ≠ 格数 {dirs.Length}", nameof(neighbors));

		int n = dirs.Length;
		if (!(capKm > 0)) return EmptySeeds(n);

		var dist = new double[n];
		Array.Fill(dist, double.PositiveInfinity);
		var seedId = new int[n];
		Array.Fill(seedId, -1);

		var heap = new PriorityQueue<int, double>(Math.Max(4, seeds.Count));
		foreach (Seed seed in seeds)
		{
			if ((uint)seed.Cell >= (uint)n) continue;
			double d = seed.DistKm;
			if (double.IsNaN(d) || d < 0.0 || double.IsPositiveInfinity(d) || d > capKm) continue;
			if (d > dist[seed.Cell]) continue;                         // 已有更近的源
			if (d == dist[seed.Cell] && seedId[seed.Cell] >= 0 && seedId[seed.Cell] <= seed.Id) continue;
			dist[seed.Cell] = d;
			seedId[seed.Cell] = seed.Id;
			heap.Enqueue(seed.Cell, d);
		}

		while (heap.TryDequeue(out int i, out double priority))
		{
			if (priority > dist[i]) continue;            // 过期条目：这个格已被更短的路更新过
			if (priority > capKm) break;                 // 堆按距离升序 ⇒ 余下的更远，不必再扩展

			foreach (int j in neighbors[i])
			{
				if (passable != null && !passable(i, j)) continue;
				double nd = priority + EdgeKm(dirs[i], dirs[j]);
				if (nd >= dist[j] || nd > capKm) continue;
				dist[j] = nd;
				seedId[j] = seedId[i];
				heap.Enqueue(j, nd);
			}
		}

		var distKm = new float[n];
		for (int i = 0; i < n; i++)
			distKm[i] = double.IsPositiveInfinity(dist[i]) ? (float)capKm : (float)dist[i];
		return new SeedField(distKm, seedId);
	}

	static SeedField EmptySeeds(int n)
	{
		var distKm = new float[n];
		Array.Fill(distKm, float.PositiveInfinity);
		var seedId = new int[n];
		Array.Fill(seedId, -1);
		return new SeedField(distKm, seedId);
	}

	/// <summary>两格心之间的大圆距离（km）。入参是球面单位方向；非单位向量也可传（内部夹紧）。</summary>
	static double EdgeKm(Vector3 a, Vector3 b)
	{
		double dot = a.Dot(b);
		if (dot > 1.0) dot = 1.0;
		else if (dot < -1.0) dot = -1.0;
		return CoordUtil.EarthRadiusKm * Math.Acos(dot);
	}
}
