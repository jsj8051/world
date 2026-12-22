using System;
using World.Data;

namespace World.Logic;

/// <summary>预设仅提供缺省选择。显式值交由各自的领域校验，不能用预设掩盖错误。</summary>
internal static class GenerationPresets
{
	internal static WorldAlgorithms Expand(StaticTerrainStyle style, WorldAlgorithms requested)
	{
		ArgumentNullException.ThrowIfNull(requested);
		bool regional = style switch
		{
			StaticTerrainStyle.FixedCoast => false,
			StaticTerrainStyle.Regional => true,
			_ => throw new ArgumentException($"地形/预设未登记 {style}"),
		};
		return new WorldAlgorithms
		{
			Growth = requested.Growth ?? new(regional ? "axis-guided" : "isotropic"),
			Coast = requested.Coast ?? new(regional ? "regional" : "fixed"),
			Relief = requested.Relief ?? new(regional ? "regional" : "base"),
			Basins = requested.Basins ?? new(regional ? "interior" : "standard"),
			Routing = requested.Routing ?? (regional ? HydrologyAlgorithms.ValleyConfluence : HydrologyAlgorithms.LowestNeighbor),
			Carving = requested.Carving ?? new("valley"),
			Alluvium = requested.Alluvium ?? new(regional ? "bank" : "none"),
			Deltas = requested.Deltas ?? new(regional ? "extend" : "none"),
			Climate = requested.Climate ?? new("regional"),
			Circulation = requested.Circulation ?? new("regional"),
			Monthly = requested.Monthly ?? new("seasonal"),
			Soil = requested.Soil ?? new("regional"),
			Supply = requested.Supply ?? new("regional"),
			Classification = requested.Classification ?? new("koppen"),
			Runoff = requested.Runoff ?? HydrologyAlgorithms.RegionalRunoffRule,
		};
	}
}
