using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>最终地表的最近陆块、最近河道和对应图距。读取存档时直接恢复四列。</summary>
public sealed class FinalSpatialIndex
{
	/// <summary>每格最近陆块号（含海格——海上问"最近的陆"即得；陆格 = 自身）。</summary>
	public ReadOnlyColumn<int> NearestLandmassId { get; }
	/// <summary>每格到最近陆块的图距（跳数；陆格 = 0）。</summary>
	public ReadOnlyColumn<int> NearestLandmassDistHops { get; }
	/// <summary>每格最近河流格索引（−1 = 无河流数据）与其图距。</summary>
	public ReadOnlyColumn<int> NearestRiverCell { get; }
	public ReadOnlyColumn<int> NearestRiverDistHops { get; }

	internal TerrainFacts Terrain { get; }
	internal ReadOnlyColumn<bool> RiverMask { get; }

	internal FinalSpatialIndex(TerrainFacts terrain, ReadOnlyColumn<bool> riverMask,
		ReadOnlyColumn<int> riverCell, ReadOnlyColumn<int> riverDistance)
	{
		Terrain = terrain;
		RiverMask = riverMask;
		NearestLandmassId = terrain.NearestLandmassId;
		NearestLandmassDistHops = terrain.FinalDistToLand;
		NearestRiverCell = riverCell;
		NearestRiverDistHops = riverDistance;
	}

	/// <summary>地形划分已计算最近陆块和距离，发布时只需传播河格编号。</summary>
	internal static FinalSpatialIndex Build(Ball ball, TerrainFacts terrain, ReadOnlyColumn<bool> isRiver)
	{
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(terrain);
		ArgumentNullException.ThrowIfNull(isRiver);
		if (terrain.Grid != ball || terrain.HeightM.Length != ball.CellDirs.Length || isRiver.Length != ball.CellDirs.Length)
			throw new ArgumentException("地形和河格必须与索引网格等长");

		var river = GridConnectivity.NearestSources(ball, i => isRiver[i] ? i : -1);
		return new FinalSpatialIndex(terrain, isRiver,
			ReadOnlyColumn.Own(river.Labels), ReadOnlyColumn.Own(river.Hops));
	}
}
