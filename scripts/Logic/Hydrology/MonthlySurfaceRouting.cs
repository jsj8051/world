using System;
using System.Threading;
using World.H3Grid;

namespace World.Logic;

/// <summary>同一地形上的逐月出流。库存和沿程交换以 km³ 扣账，断面输出为时段平均 m³/s。</summary>
internal sealed class MonthlySurfaceRouting
{
	internal const double SecondsPerYear = 365 * 86400d;
	// 亚格河床约占格面积的 0.5%，地下水以有限的排泄速率向河道补给。
	// 已越过岸缘的水按 30 天特征时间排出，前月蓄水可在无雨时继续补给下游。
	const double LakeRecessionDays = 30;
	const double ChannelAreaFraction = 0.005;
	const double BaseflowMmPerYear = 60;
	const double AquiferCapacityMm = 200;
	const double RechargeFraction = 0.15;
	readonly double[] _areas;
	readonly bool[] _ocean;
	readonly int[] _downstream;
	readonly int[] _upstreamFirst;
	readonly double[] _pondCapacity;
	readonly double[] _incoming;

	internal MonthlySurfaceRouting(Ball ball, double[] areas, float[] heights, float sea, HydrologyRoutingPlan plan)
	{
		plan.ValidateSource(ball, heights, sea);
		_areas = areas;
		var routing = plan.Surface;
		_downstream = plan.Flow.Downstream;
		_ocean = plan.Flow.IsOcean;
		_upstreamFirst = plan.UpstreamFirst;
		_pondCapacity = new double[heights.Length];
		_incoming = new double[heights.Length];
		for (int i = 0; i < heights.Length; i++)
		{
			if (_ocean[i]) continue;
			_pondCapacity[i] = _downstream[i] < 0 ? double.PositiveInfinity
				: BankDepthM(ball, heights, routing, i) * areas[i] / 1000;
		}
	}

	internal static double BankDepthM(Ball ball, float[] heights, HydrologyRoutingSurface routing, int cell)
	{
		float lowestNeighbor = float.PositiveInfinity;
		foreach (int neighbor in ball.CellNeighbors[cell]) lowestNeighbor = Math.Min(lowestNeighbor, heights[neighbor]);
		return Math.Max(0, Math.Min(lowestNeighbor - heights[cell], routing.FillDepthM[cell]));
	}

	internal float[] Settle(int samples, double[] surface, double[] groundwater, double[] standing,
		float[] localRunoffMm, double[] evaporationDemand, float[] evaporationMm, double[] sky,
		ref double evaporatedKm3, ref double oceanKm3, CancellationToken cancellation)
	{
		var incoming = _incoming;
		Array.Clear(incoming);
		var discharge = new float[surface.Length];
		double seconds = SecondsPerYear / samples;
		double lakeReleaseFraction = 1 - Math.Exp(-seconds / (LakeRecessionDays * 86400));
		foreach (int cell in _upstreamFirst)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (_ocean[cell]) { oceanKm3 += incoming[cell]; continue; }
			double km3PerMm = _areas[cell] / 1e6;
			double soilCapacity = PlanetWaterCycle.SoilCapacityMm * km3PerMm;
			double freshRunoff = Math.Max(0, surface[cell] - soilCapacity);
			surface[cell] = Math.Min(surface[cell], soilCapacity);
			double aquiferCapacity = AquiferCapacityMm * km3PerMm;
			double baseflow = Math.Min(groundwater[cell], BaseflowMmPerYear * km3PerMm / samples);
			groundwater[cell] -= baseflow;
			double recharge = Math.Min(freshRunoff * RechargeFraction, Math.Max(0, aquiferCapacity - groundwater[cell]));
			groundwater[cell] += recharge;
			freshRunoff -= recharge;
			localRunoffMm[cell] += (float)(freshRunoff / km3PerMm);
			double water = incoming[cell] + freshRunoff + baseflow + standing[cell];

			// 干燥河床吸收过境水。水进入地下库存，后续月份可通过基流重新出露。
			double bedDeficit = Math.Max(0, soilCapacity - surface[cell]) * ChannelAreaFraction;
			double seepage = Math.Min(water, Math.Min(bedDeficit, Math.Max(0, aquiferCapacity - groundwater[cell])));
			groundwater[cell] += seepage;
			water -= seepage;
			double vapor = Math.Min(water, evaporationDemand[cell] * ChannelAreaFraction);
			water -= vapor;
			sky[cell] += vapor;
			evaporationMm[cell] += (float)(vapor / km3PerMm);
			evaporatedKm3 += vapor;

			double outflow = _pondCapacity[cell] > 0
				? Math.Max(0, water - _pondCapacity[cell]) * lakeReleaseFraction : water;
			standing[cell] = water - outflow;
			water = outflow;
			discharge[cell] = (float)(water * 1e9 / seconds);
			if (_downstream[cell] >= 0) incoming[_downstream[cell]] += water;
		}
		return discharge;
	}
}
