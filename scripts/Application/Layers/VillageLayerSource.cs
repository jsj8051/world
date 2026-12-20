using System;
using System.Collections.Generic;
using World.Data.Civilization;
using World.Render;

namespace World.Application.Layers;

/// <summary>固定本帧的点选数据与圆点位置。仅人口变化时无需重建坐标。</summary>
internal sealed class VillageLayerSource : IMapLayerDataSource<IReadOnlyCollection<ulong>>
{
	CivilizationSnapshot _displayed;

	public IReadOnlyCollection<ulong> Current => _displayed?.OccupiedCells ?? Array.Empty<ulong>();
	public event Action Changed;

	internal bool Refresh(CivilizationSnapshot snapshot)
	{
		if (snapshot == null || ReferenceEquals(_displayed, snapshot)) return false;
		bool positionsChanged = !ReferenceEquals(Current, snapshot.OccupiedCells);
		_displayed = snapshot;
		if (positionsChanged) Changed?.Invoke();
		return true;
	}

	internal bool TryGetPopulation(ulong cellId, out int population)
	{
		population = 0;
		return _displayed != null && _displayed.TryGetPopulation(cellId, out population);
	}
}
