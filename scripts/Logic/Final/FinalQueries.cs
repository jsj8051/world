using System;
using System.Threading;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>生成与导入分别提供空间索引。取水必须基于同一地表、河网和索引完成。</summary>
internal sealed class FinalQueries
{
	internal FinalSpatialIndex Index { get; }
	internal SurfaceMap Surface { get; }
	internal HydrologyFacts Hydrology { get; }
	internal ReadOnlyColumn<WaterAccess> WaterAccess { get; }

	FinalQueries(SurfaceMap surface, HydrologyFacts hydrology, FinalSpatialIndex index, WaterAccess[] access)
	{
		Surface = surface;
		Hydrology = hydrology;
		Index = index;
		WaterAccess = ReadOnlyColumn.Own(access);
	}

	internal static FinalQueries Prepare(SurfaceMap surface, HydrologyFacts hydrology,
		FinalSpatialIndex index, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		ArgumentNullException.ThrowIfNull(surface);
		ArgumentNullException.ThrowIfNull(hydrology);
		ArgumentNullException.ThrowIfNull(index);
		var terrain = surface.Terrain;
		if (terrain != hydrology.Terrain || terrain != index.Terrain || surface.Lakes != hydrology.Lakes
			|| surface.Lakes.DepressionIdOf != hydrology.Basins.BasinId
			|| surface.SeaLevelM != terrain.SeaLevelM || index.RiverMask != hydrology.Rivers.IsRiver)
			throw new InvalidOperationException("地表、水文和索引的来源不一致");
		int n = terrain.Grid.CellIds.Length;
		if (surface.Count != n || index.NearestLandmassId.Length != n || index.NearestLandmassDistHops.Length != n
			|| index.NearestRiverCell.Length != n || index.NearestRiverDistHops.Length != n
			|| index.RiverMask.Length != n || hydrology.Rivers.Downstream.Length != n
			|| hydrology.Rivers.RunoffAccumKm3.Length != n || hydrology.Lakes.DepressionIdOf.Length != n
			|| hydrology.Rivers.SeasonalRunoffKm3?.Length != n)
			throw new InvalidOperationException("地表、水文和索引列必须与网格等长");
		var access = FreshWaterAccess.Build(terrain.Grid, surface, hydrology.Rivers);
		cancellation.ThrowIfCancellationRequested();
		return new FinalQueries(surface, hydrology, index, access);
	}
}
