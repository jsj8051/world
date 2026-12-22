using System;
using System.Collections.Generic;
using System.Threading;
using Godot;                 // 仅 Vector3 结构体（纯值类型）；测试宿主可用
using World.Utils;
using World.Utils.H3;

namespace World.H3Grid;

/// <summary>
/// H3 球壳的顶点侧（"角"）：唯一顶点表、球面坐标、id → 下标反查。三者同生共死，
/// <see cref="Ball"/> 是唯一构造者与持有者；本类只做内聚，不解耦——消费者本来也都经 <see cref="Ball"/> 拿到它们。
/// <para>完整球壳有 2N−4 个顶点。按实际 H3 角点去重、排序，不依赖输入格序。</para>
/// </summary>
public sealed class BallVertices
{
	/// <summary>全部唯一顶点 id（升序——排序保证网格可复现）。</summary>
	public ReadOnlyColumn<ulong> Ids { get; }

	/// <summary>顶点球面坐标（与 <see cref="Ids"/> 一一对应；半径 = <c>Ball.Radius</c> 同尺度）。</summary>
	public ReadOnlyColumn<Vector3> Positions { get; }

	readonly Dictionary<ulong, int> _idToIndex;

	internal static BallVertices Build(ulong[] cellIds, float radius, CancellationToken cancellation)
	{
		// 分批读取，每格独占六个槽，五边形末尾补空。复用暂存区，避免全图同时驻留六份角点。
		const int batchSize = 65536;
		var slots = new ulong[6 * Math.Min(cellIds.Length, batchSize)];
		var unique = new HashSet<ulong>(Math.Max(0, 2 * cellIds.Length - 4));
		for (int first = 0; first < cellIds.Length; first += batchSize)
		{
			int count = Math.Min(batchSize, cellIds.Length - first);
			BackgroundParallelism.ForRanges(count, 2048, cancellation, (start, end) =>
			{
				var buffer = new ulong[6];
				for (int i = start; i < end; i++)
				{
					var ids = H3.ReadCellVertices(cellIds[first + i], buffer);
					ids.CopyTo(slots.AsSpan(6 * i, 6));
					if (ids.Length == 5) slots[6 * i + 5] = H3.Null;
				}
			});
			for (int i = 0; i < 6 * count; i++)
				if (slots[i] != H3.Null) unique.Add(slots[i]);
		}
		cancellation.ThrowIfCancellationRequested();
		var sorted = new ulong[unique.Count];
		unique.CopyTo(sorted);
		Array.Sort(sorted);
		return new BallVertices(sorted, radius, cancellation);
	}

	BallVertices(ulong[] ids, float radius, CancellationToken cancellation)
	{
		Ids = ReadOnlyColumn.Own(ids);
		var positions = new Vector3[ids.Length];
		BackgroundParallelism.ForRanges(ids.Length, 4096, cancellation, (start, end) =>
		{
			for (int i = start; i < end; i++)
				positions[i] = CoordUtil.LatLngToSphere(H3.VertexToLatLng(ids[i]), radius);
		});
		Positions = ReadOnlyColumn.Own(positions);
		_idToIndex = new Dictionary<ulong, int>(ids.Length);
		for (int i = 0; i < ids.Length; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			_idToIndex.Add(ids[i], i);
		}
	}

	public int Count => Ids.Length;

	/// <summary>顶点 id → 顶点下标（查不到即抛：id 域错误当场暴露）。
	/// 用字典而非二分：实测 20 万次查询 &lt;1ms，查询不是瓶颈。</summary>
	public int IndexOf(ulong vertexId)
	{
		if (_idToIndex.TryGetValue(vertexId, out int idx)) return idx;
		throw new InvalidOperationException($"顶点 {H3.H3ToString(vertexId)} 不在共享顶点表");
	}

	/// <summary>顶点 id → 球面坐标（查不到即抛）。采样器最常用的组合口。</summary>
	public Vector3 PositionOf(ulong vertexId) => Positions[IndexOf(vertexId)];
}
