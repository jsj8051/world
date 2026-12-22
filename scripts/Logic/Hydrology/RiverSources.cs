using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>面流先汇水，再在有足够来水与集水面积的谷地形成河道。过境河不重复判源。</summary>
internal static class RiverSources
{
	internal static RiverNetwork Mark(Ball ball, ClassifiedTerrain terrain, RiverNetwork rivers,
		HydrologyRoutingPlan plan)
	{
		if (rivers.Source?.Routing != plan.Origin || rivers.Source.Climate.Terrain != terrain
			|| terrain.Geometry.Grid != ball)
			throw new ArgumentException("判源与汇流的地貌或路由来源不一致", nameof(rivers));
		var upstreamFirst = plan.LandUpstreamFirst;
		var mapped = new bool[ball.CellIds.Length];
		var geometry = terrain.Geometry;
		var regions = terrain.Regions;
		var landArea = new double[geometry.FinalLandmassCount];
		var area = ball.ExactCellAreasKm2;
		foreach (int i in upstreamFirst)
			if (geometry.FinalLand[i]) landArea[geometry.FinalLandmassId[i]] += area[i];

		foreach (int i in upstreamFirst)
		{
			int next = rivers.Downstream[i];
			if (next < 0)
			{
				mapped[i] = false;
				continue;
			}
			if (!mapped[i])
			{
				if (rivers.DischargeM3s(i) < RiverNetwork.MappedMeanDischargeM3s) continue;
				double threshold = regions[i].Form switch
				{
					Landform.MountainRange or Landform.Mountains => 4500,
					Landform.Plain or Landform.Basin => 8000,
					_ => 6000,
				};
				// 小岛可由短谷供水，但不能让孤立单格充当整个集水区。
				double islandLimit = landArea[geometry.FinalLandmassId[i]] * 0.15;
				if (rivers.FlowAccumKm2[i] < Math.Min(threshold, islandLimit)
					|| (area[i] < 4500 && rivers.FlowAccum[i] == 1)) continue;
				mapped[i] = true;
			}
			if (geometry.FinalLand[next]) mapped[next] = true;
		}
		return rivers with { IsRiver = ReadOnlyColumn.Own(mapped) };
	}
}
