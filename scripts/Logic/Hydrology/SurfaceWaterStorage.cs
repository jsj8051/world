using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>地形改变后，按新湖盆容量转移已有存水；不重复降雨、蒸发、渗透或基流结算。</summary>
internal sealed class SurfaceWaterStorage(Ball ball)
{
	internal PlanetWaterState Redistribute(PlanetWaterState source, float[] previousHeights, HydrologyRoutingPlan previousRouting,
		float[] heights, float seaLevelM, HydrologyRoutingPlan routing, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		routing.ValidateSource(ball, heights, seaLevelM);
		previousRouting.ValidateSource(ball, previousHeights, seaLevelM);
		var soil = source.SoilKm3.ToArray();
		var groundwater = source.GroundwaterKm3.ToArray();
		var standing = source.StandingKm3.ToArray();
		double ocean = source.OceanKm3;
		var areas = ball.ExactCellAreasKm2;
		foreach (int cell in routing.UpstreamFirst)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (routing.Flow.IsOcean[cell])
			{
				ocean += soil[cell] + groundwater[cell] + standing[cell];
				soil[cell] = groundwater[cell] = standing[cell] = 0;
				continue;
			}
			int downstream = routing.Flow.Downstream[cell];
			if (downstream < 0) continue;
			double capacityKm3 = MonthlySurfaceRouting.BankDepthM(ball, heights, routing.Surface, cell) * areas[cell] / 1000;
			// Preserve the representative year's finite lake recession: unchanged ponds may still hold
			// water above their bank. Only lost capacity or an opened channel displaces that water now.
			double previousCapacityKm3 = previousRouting.Flow.Downstream[cell] < 0 ? double.PositiveInfinity
				: MonthlySurfaceRouting.BankDepthM(ball, previousHeights, previousRouting.Surface, cell) * areas[cell] / 1000;
			double retainedRecessionKm3 = capacityKm3 > 0 ? Math.Max(0, source.StandingKm3[cell] - previousCapacityKm3) : 0;
			double overflowKm3 = Math.Max(0, standing[cell] - capacityKm3 - retainedRecessionKm3);
			standing[cell] -= overflowKm3;
			standing[downstream] += overflowKm3;
		}
		var result = new PlanetWaterState(ocean, soil, source.SkyKm3, groundwater, standing);
		if (Math.Abs(result.TotalKm3 - source.TotalKm3) > Math.Max(1e-8, source.TotalKm3 * 1e-11))
			throw new InvalidOperationException("地形变化后的存水转移不守恒");
		return result;
	}
}
