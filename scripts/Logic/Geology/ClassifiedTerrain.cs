using System;
using World.Data;

namespace World.Logic;

internal enum TerrainOrigin { Supplied, Standalone, Carved, Imported }

/// <summary>按最终岸线对齐的地形与地貌。高程本身不足以推导山系、盆地等成因分区。</summary>
internal sealed class ClassifiedTerrain
{
	readonly TerrainRegion[] _regions;
	internal TerrainOrigin Origin { get; }
	internal TerrainFacts Geometry { get; }
	internal ReadOnlySpan<TerrainRegion> Regions => _regions;

	/// <summary>接管本次地形生成独占的分区数组。</summary>
	internal ClassifiedTerrain(TerrainFacts geometry, TerrainRegion[] regions, TerrainOrigin origin = TerrainOrigin.Supplied)
	{
		if (regions.Length != geometry.HeightM.Length)
			throw new ArgumentException("地貌分区与地形格数不一致", nameof(regions));
		Geometry = geometry;
		Origin = origin;
		_regions = regions;
	}

	internal void RequireGenerationInput()
	{
		if (Origin is TerrainOrigin.Standalone or TerrainOrigin.Imported)
			throw new InvalidOperationException("单独地形或导入地形不能作为整图生成的定形结果");
	}

	/// <summary>仅修正出露和沉没格。河谷下切不改变原有山系的地貌和海拔等级。</summary>
	internal static ClassifiedTerrain AfterCarving(TerrainFacts geometry, ReadOnlySpan<TerrainRegion> original)
	{
		var terrain = new ClassifiedTerrain(geometry, original.ToArray(), TerrainOrigin.Carved);
		var regions = terrain._regions;
		for (int i = 0; i < original.Length; i++)
		{
			if (!geometry.FinalLand[i]) regions[i] = default;
			else if (original[i].Form == Landform.Ocean)
				regions[i] = new TerrainRegion(Landform.Plain, ElevationLevel.Lowland);
		}
		return terrain;
	}
}
