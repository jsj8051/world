using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>地块和一环邻域可取用的最佳水源，独立于河流符号的显示层级。</summary>
internal static class FreshWaterAccess
{
	internal static WaterAccess[] Build(Ball ball, SurfaceMap surface, RiverNetwork rivers)
	{
		var access = new WaterAccess[ball.CellIds.Length];
		for (int i = 0; i < access.Length; i++)
		{
			if (!rivers.IsRiver[i] && surface[i].Kind != SurfaceKind.Lake) continue;
			var source = rivers.IsSeasonal(i) ? WaterAccess.Seasonal : WaterAccess.Perennial;
			if (access[i] < source) access[i] = source;
			foreach (int neighbor in ball.CellNeighbors[i])
				if (!surface[neighbor].IsWater && access[neighbor] < source)
					access[neighbor] = source;
		}
		return access;
	}
}
