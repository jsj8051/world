using System;
using System.Collections.Generic;
using System.Linq;
using Godot;                 // 仅 Vector3 结构体（纯值类型）；测试宿主可用
using World.Utils.H3;

namespace World.H3Grid;

/// <summary>
/// H3 球壳的顶点侧（"角"）：唯一顶点表、球面坐标、id → 下标反查。三者同生共死，
/// <see cref="Ball"/> 是唯一构造者与持有者；本类只做内聚，不解耦——消费者本来也都经 <see cref="Ball"/> 拿到它们。
/// <para>顶点数是派生量（2N−4，由格角点去重而来），只能从 H3 角点查得，故由 Ball 灌入，本类不自算。</para>
/// </summary>
public sealed class BallVertices
{
	/// <summary>全部唯一顶点 id（升序——排序保证网格可复现）。</summary>
	public ulong[] Ids { get; }

	/// <summary>顶点球面坐标（与 <see cref="Ids"/> 一一对应；半径 = <c>Ball.Radius</c> 同尺度）。</summary>
	public Vector3[] Positions { get; }

	readonly Dictionary<ulong, int> _idToIndex;

	/// <param name="ids">升序的唯一顶点 id（由 <c>Ball</c> 去重后灌入）。</param>
	/// <param name="radius">球半径（与格心同尺度）。</param>
	internal BallVertices(ulong[] ids, float radius)
	{
		Ids = ids ?? throw new ArgumentNullException(nameof(ids));
		Positions = ids.Select(v => World.Utils.CoordUtil.LatLngToSphere(H3.VertexToLatLng(v), radius)).ToArray();
		_idToIndex = ids.Select((id, i) => (id, i)).ToDictionary(t => t.id, t => t.i);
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
