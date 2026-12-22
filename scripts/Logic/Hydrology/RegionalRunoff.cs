using System;
using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>每个流域只汇流一次。累计全年水量与有符号的季节分量，按需查询断面流量。</summary>
internal static class RegionalRunoff
{
	internal static RiverNetwork Route(Ball ball, ClassifiedTerrain terrain, ClimateFacts climate,
		HydrologyRoutingPlan plan, CancellationToken cancellation)
		=> Accumulate(ball, terrain, climate, plan, cancellation, true);

	internal static RiverNetwork Annual(Ball ball, ClassifiedTerrain terrain, ClimateFacts climate,
		HydrologyRoutingPlan plan, CancellationToken cancellation)
		=> Accumulate(ball, terrain, climate, plan, cancellation, false);

	static RiverNetwork Accumulate(Ball ball, ClassifiedTerrain terrain, ClimateFacts climate,
		HydrologyRoutingPlan plan, CancellationToken cancellation, bool withSeason)
	{
		ArgumentNullException.ThrowIfNull(climate);
		climate.ValidateTerrain(terrain);
		terrain.RequireGenerationInput();
		var geometry = terrain.Geometry;
		if (geometry.Grid != ball || terrain.Origin == TerrainOrigin.Carved && !plan.Origin.AfterCarving)
			throw new ArgumentException("汇流网格或路由与定形结果不一致", nameof(plan));
		plan.ValidateSource(ball, geometry.HeightM, geometry.SeaLevelM);
		var regions = terrain.Regions;
		int n = climate.Count;
		var counts = new int[n];
		Array.Fill(counts, 1);
		var areas = ball.ExactCellAreasKm2.ToArray();
		var volume = new double[n];
		var seasonal = new double[n];
		var area = ball.ExactCellAreasKm2;
		for (int k = 0; k < plan.LandUpstreamFirst.Length; k++)
		{
			if ((k & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			int i = plan.LandUpstreamFirst[k];
			var cell = climate[i];
			float depth = RunoffDepth(regions[i].Form, cell);
			double contribution = depth * area[i] / 1e6;
			volume[i] += contribution;
			double season = !withSeason ? 0 : cell.WetSeason switch
			{
				RainSeason.Monsoon => 0.91, RainSeason.SummerWet => 0.62, RainSeason.WinterWet => -0.65,
				_ => cell.Seasons == ThermalSeason.Stable ? 0 : 0.22
			};
			seasonal[i] += (ball.CellDirs[i].Y >= 0 ? season : -season) * contribution;
			int downstream = plan.Flow.Downstream[i];
			if (downstream < 0 || plan.Flow.IsOcean[downstream]) continue;
			counts[downstream] += counts[i];
			areas[downstream] += areas[i];
			volume[downstream] += volume[i];
			seasonal[downstream] += seasonal[i];
		}
		return RiverNetwork.FromRunoff(plan, climate, withSeason ? HydrologyAlgorithms.RegionalRunoffRule : HydrologyAlgorithms.AnnualRunoffRule,
			counts, areas, volume, seasonal);
	}

	// 经验径流系数直接给出供河网制图的水量尺度，不建立逐月降水或蒸发场。
	static float RunoffDepth(Landform terrain, CellClimate cell)
	{
		ReadOnlySpan<float> yieldByRain = [0, 1, 12, 75, 210, 470, 830];
		float slope = terrain switch
		{
			Landform.MountainRange or Landform.Mountains => 1.45f,
			Landform.Hills or Landform.Plateau => 1.16f, Landform.Basin => 0.8f, _ => 1,
		};
		float retention = cell.Temperature switch
		{
			TemperatureLevel.Frigid => 0.25f, TemperatureLevel.Hot => 0.84f, TemperatureLevel.Scorching => 0.62f, _ => 1,
		};
		return yieldByRain[(int)cell.Rainfall] * slope * retention;
	}
}
