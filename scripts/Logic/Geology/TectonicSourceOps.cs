using System;
using System.Collections.Generic;
using World.Data;

namespace World.Logic;

/// <summary>
/// 逐边构造来源分类：每条活动边在产生构造响应的那一侧产出一个 <see cref="TectonicSource"/>。
/// 通道由运动类型与该侧格的壳型决定；上下盘规则与 <see cref="PlateBoundaryOps.Overrides"/> 相同。
/// </summary>
public static class TectonicSourceOps
{
	/// <summary>沿用已分类的边界，按边号和 A、B 侧顺序发出来源。</summary>
	internal static IEnumerable<TectonicSource> Enumerate(PlateBoundarySet boundaries, CrustField crust,
		PlateBoundaryFields fields)
	{
		for (int k = 0; k < boundaries.Edges.Length; k++)
		{
			var kind = fields.EdgeKind[k];
			if (kind is BoundaryKind.Transform or BoundaryKind.Inactive) continue;
			var edge = boundaries.Edges[k];
			var a = crust.Type[edge.CellA];
			var b = crust.Type[edge.CellB];
			if (TryChannelOf(kind, a, b, fields.EdgeRoleA[k] == BoundarySideRole.Overriding, out var channelA))
				yield return new TectonicSource(k, edge.CellA, channelA);
			if (TryChannelOf(kind, b, a, fields.EdgeRoleB[k] == BoundarySideRole.Overriding, out var channelB))
				yield return new TectonicSource(k, edge.CellB, channelB);
		}
	}

	/// <summary>
	/// 本侧通道。汇聚按两侧壳型分碰撞 / 弧 / 俯冲；张裂只在两侧都陆壳时成裂谷，
	/// 陆洋张裂的陆侧是被动边缘（不产通道），洋侧成洋中脊。
	/// </summary>
	public static bool TryChannelOf(BoundaryKind kind, CrustType mine, CrustType other,
		bool mineRides, out TectonicChannel channel)
	{
		bool mineContinental = mine == CrustType.Continental;
		bool otherContinental = other == CrustType.Continental;

		switch (kind)
		{
			case BoundaryKind.Divergent:
				if (mineContinental && otherContinental) { channel = TectonicChannel.ContinentalRift; return true; }
				if (!mineContinental) { channel = TectonicChannel.OceanicRidge; return true; }
				channel = default;
				return false;
			case BoundaryKind.Convergent:
				if (mineContinental && otherContinental) { channel = TectonicChannel.ContinentalCollision; return true; }
				if (mineContinental != otherContinental)
				{
					channel = mineContinental ? TectonicChannel.ContinentalArc : TectonicChannel.Subduction;
					return true;
				}
				channel = mineRides ? TectonicChannel.OceanicArc : TectonicChannel.Subduction;
				return true;
			default:
				channel = default;
				return false;
		}
	}

	/// <summary>该格最近源的活动强度 ∈ [0,1]；无源 = 0。</summary>
	public static float StrengthAt(TectonicInfluenceField field, int cell, IReadOnlyList<float> edgeMotion)
	{
		if (field.SourceIndex.Length == 0) return 0f;
		int source = field.SourceIndex[cell];
		if (source < 0) return 0f;
		float motion = edgeMotion[field.Sources[source].EdgeIndex];
		return MathF.Min(1f, MathF.Abs(motion) / PlateBoundaryOps.MotionScale);
	}
}
