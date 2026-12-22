using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 板块边界的逐边快照：由几何（<see cref="PlateBoundarySet"/>）+ 板块表 + 逐格壳型算出的运动 / 类型 / 两侧角色。
/// 所有场都是 <see cref="Build"/> 的纯函数产物（无随机），可随时按新参数重建。
/// </summary>
public sealed class PlateBoundaryFields
{
	/// <summary>逐边法向相对速率（按边的规范方向 CellA→CellB 计算）。</summary>
	public ReadOnlyColumn<float> EdgeMotion { get; }
	/// <summary>逐边类型（汇聚 / 张裂 / 走滑，阈值与山带共用 <see cref="PlateBoundaryOps.ActiveMotion"/>）。</summary>
	public ReadOnlyColumn<BoundaryKind> EdgeKind { get; }
	/// <summary>逐边 A 侧角色（CellA 所在侧；非汇聚 = None）。</summary>
	public ReadOnlyColumn<BoundarySideRole> EdgeRoleA { get; }
	/// <summary>逐边 B 侧角色（CellB 所在侧）。</summary>
	public ReadOnlyColumn<BoundarySideRole> EdgeRoleB { get; }

	internal PlateBoundaryFields(float[] edgeMotion, BoundaryKind[] edgeKind, BoundarySideRole[] edgeRoleA,
		BoundarySideRole[] edgeRoleB)
	{
		EdgeMotion = ReadOnlyColumn.Own(edgeMotion);
		EdgeKind = ReadOnlyColumn.Own(edgeKind);
		EdgeRoleA = ReadOnlyColumn.Own(edgeRoleA);
		EdgeRoleB = ReadOnlyColumn.Own(edgeRoleB);
	}

	/// <summary>由边界集、板块表与逐格壳型算逐边事实。入参须同属一次板块划分。</summary>
	public static PlateBoundaryFields Build(Ball ball, PlateBoundarySet boundaries,
		CrustField crust, Plate[] plates)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (boundaries == null) throw new ArgumentNullException(nameof(boundaries));
		if (crust == null) throw new ArgumentNullException(nameof(crust));
		if (plates == null) throw new ArgumentNullException(nameof(plates));

		int n = ball.CellDirs.Length;
		if (boundaries.CellEdgeStart.Length != n + 1)
			throw new ArgumentException("边界集与球壳格数不一致", nameof(boundaries));

		int edgeCount = boundaries.Edges.Length;
		var edgeMotion = new float[edgeCount];
		BackgroundParallelism.ForEachIndex(edgeCount, k =>
		{
			var edge = boundaries.Edges[k];
			edgeMotion[k] = PlateBoundaryOps.MotionOfEdge(ball.CellDirs[edge.CellA], ball.CellDirs[edge.CellB],
				plates[edge.PlateA], plates[edge.PlateB]);
		});
		return Classify(boundaries, plates, crust, edgeMotion);
	}

	/// <summary>同一对板块的不同边可能跨越不同壳型，按每条边的实际两侧决定上下盘。</summary>
	internal static PlateBoundaryFields Classify(PlateBoundarySet boundaries, Plate[] plates, CrustField crust, float[] edgeMotion)
	{
		int edgeCount = boundaries.Edges.Length;
		if (edgeMotion.Length != edgeCount)
			throw new ArgumentException("边界运动与边数不一致", nameof(edgeMotion));
		var edgeKind = new BoundaryKind[edgeCount];
		var edgeRoleA = new BoundarySideRole[edgeCount];
		var edgeRoleB = new BoundarySideRole[edgeCount];
		for (int k = 0; k < edgeCount; k++)
		{
			float motion = edgeMotion[k];
			if (!float.IsFinite(motion)) throw new ArgumentException($"边 {k} 的运动不是有限值", nameof(edgeMotion));
			edgeKind[k] = PlateBoundaryOps.KindOf(motion);
			if (edgeKind[k] != BoundaryKind.Convergent) continue;
			var edge = boundaries.Edges[k];
			bool aRides = PlateBoundaryOps.Overrides(edge, crust, plates);
			edgeRoleA[k] = aRides ? BoundarySideRole.Overriding : BoundarySideRole.Underthrusting;
			edgeRoleB[k] = aRides ? BoundarySideRole.Underthrusting : BoundarySideRole.Overriding;
		}

		return new PlateBoundaryFields(edgeMotion, edgeKind, edgeRoleA, edgeRoleB);
	}
}
