using World.Data;
using System;
using System.Collections.Generic;
using Godot;
using World.H3Grid;
using World.Utils;
using World.Utils.H3;

namespace World.Logic;

/// <summary>区域气候使用的父格映射，低分辨率地图沿用原始网格。</summary>
internal sealed class CoarseLayer
{
	public int Count => Dirs.Length;

	/// <summary>细层格 → 粗层格的下标（长度 = 细层格数）。</summary>
	public ReadOnlyColumn<int> CoarseOfCell { get; }

	/// <summary>粗层邻接表（下标为粗层下标）。</summary>
	public ReadOnlyColumn<ReadOnlyRow<int>> Neighbors { get; }

	/// <summary>粗层格心单位方向。</summary>
	public ReadOnlyColumn<Vector3> Dirs { get; }

	/// <summary>粗层相邻格中心距（km；跳数 ⇄ 距离的唯一折算）。</summary>
	public double NeighborKm { get; }

	CoarseLayer(int[] coarseOfCell, ReadOnlyColumn<ReadOnlyRow<int>> neighbors, ReadOnlyColumn<Vector3> dirs, double neighborKm)
		=> (CoarseOfCell, Neighbors, Dirs, NeighborKm) = (ReadOnlyColumn.Own(coarseOfCell), neighbors, dirs, neighborKm);

	internal static CoarseLayer ForClimate(Ball ball)
	{
		const int targetRes = 2;
		int n = ball.CellIds.Length;
		if (ball.Res <= targetRes)
		{
			var map = new int[n];
			for (int i = 0; i < n; i++) map[i] = i;
			return new CoarseLayer(map, ball.CellNeighbors, ball.CellDirs, SpatialScale.Of(ball).NeighborCenterKm);
		}

		var parentOfCellIds = new ulong[n];
		var distinct = new HashSet<ulong>();
		for (int i = 0; i < n; i++)
		{
			ulong parent = H3.CellToParent(ball.CellIds[i], targetRes);
			parentOfCellIds[i] = parent;
			distinct.Add(parent);
		}

		// 按 id 排序 ⇒ 粗层下标与构建顺序无关（同一个球壳永远得到同一份索引）。
		var parentIds = new List<ulong>(distinct);
		parentIds.Sort();
		int count = parentIds.Count;
		var indexOfParent = new Dictionary<ulong, int>(count);
		for (int i = 0; i < count; i++) indexOfParent[parentIds[i]] = i;

		var coarseOfCell = new int[n];
		for (int i = 0; i < n; i++) coarseOfCell[i] = indexOfParent[parentOfCellIds[i]];

		var dirs = new Vector3[count];
		for (int i = 0; i < count; i++)
			dirs[i] = CoordUtil.LatLngToSphere(H3.CellToLatLng(parentIds[i]), 1f);

		var neighbors = new ReadOnlyRow<int>[count];
		for (int i = 0; i < count; i++)
		{
			ulong[] disk = H3.GridDisk(parentIds[i], 1);
			var list = new int[Math.Max(0, disk.Length - 1)];
			int k = 0;
			foreach (ulong nb in disk)
			{
				if (nb == parentIds[i]) continue;
				list[k++] = indexOfParent[nb];
			}
			Array.Sort(list);   // 确定性（与 H3 输出顺序无关）
			neighbors[i] = new ReadOnlyRow<int>(list);
		}

		return new CoarseLayer(coarseOfCell, ReadOnlyColumn.Own(neighbors), ReadOnlyColumn.Own(dirs),
			AverageNeighborKm(neighbors, dirs));
	}

	/// <summary>粗层格心距（km）：取所有有向边的算术平均，避免单条五边形边影响核半径。</summary>
	static double AverageNeighborKm(ReadOnlyRow<int>[] neighbors, Vector3[] dirs)
	{
		double sum = 0;
		long pairs = 0;
		for (int i = 0; i < dirs.Length; i++)
		{
			foreach (int nb in neighbors[i])
			{
				sum += CoordUtil.ArcLength(dirs[i], dirs[nb], PlanetGeometry.PhysicalRadiusKm);
				pairs++;
			}
		}
		return pairs > 0 ? sum / pairs : 1.0;
	}
}
