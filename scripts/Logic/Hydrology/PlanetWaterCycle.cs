using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>雕刻轮内采样一个代表水文年。天空初始水量按季节分配，陆地与地下水库存按月连续结算。</summary>
internal sealed class PlanetWaterCycle
{
	const double MinimumSkyCapacityMm = 2;
	const double MaximumSkyCapacityMm = 80;
	internal const double SoilCapacityMm = 150;
	const double InitialSkyMm = 25;
	const double PotentialEvaporationMm = 1200;
	readonly Ball _ball;
	readonly double[] _areas;
	readonly SphericalMoistureTransport _transport;

	internal PlanetWaterCycle(Ball ball, CoarseLayer transportGrid = null)
	{
		_ball = ball;
		_areas = ball.ExactCellAreasKm2.ToArray();
		var coarse = transportGrid ?? (ball.Res > 2 ? CoarseLayer.Parent(ball, 2) : null);
		_transport = new SphericalMoistureTransport(ball, _areas, coarse);
	}

	internal WaterCycleResult Settle(PlanetWaterState source, float[] heights, float sea, float[][] temperature,
		WindSet wind, float[][] rain, CancellationToken cancellation, HydrologyRoutingPlan routingPlan,
		float[][] condensationWeights = null)
	{
		cancellation.ThrowIfCancellationRequested();
		source ??= Initialize(heights, sea);
		int count = heights.Length, months = rain.Length;
		var precipitation = new float[months][];
		if (source.SkyKm3.Count != count) throw new ArgumentException("水库存必须与世界网格等长");
		var land = source.SoilKm3.ToArray();
		var sky = source.SkyKm3.ToArray();
		var evaporation = new float[count];
		var runoff = new float[count];
		var standing = source.StandingKm3.ToArray();
		var groundwater = source.GroundwaterKm3.ToArray();
		var routing = new MonthlySurfaceRouting(_ball, _areas, heights, sea, routingPlan);
		var discharge = new float[months][];
		double ocean = source.OceanKm3, oceanDemand = 0, evaporationTotal = 0, rainTotal = 0;
		var oceanEvaporation = new double[count];
		for (int cell = 0; cell < count; cell++)
		{
			if (heights[cell] > sea) continue;
			ocean += land[cell] + groundwater[cell] + standing[cell];
			land[cell] = groundwater[cell] = standing[cell] = 0;
			for (int m = 0; m < months; m++)
				oceanEvaporation[cell] += PotentialKm3(temperature[m][cell], cell, months);
			oceanDemand += oceanEvaporation[cell];
		}
		double oceanFraction = oceanDemand > 0 ? Math.Min(1, ocean / oceanDemand) : 0;
		ocean = Math.Max(0, ocean - oceanDemand * oceanFraction);
		for (int cell = 0; cell < count; cell++)
		{
			double vapor = oceanEvaporation[cell] * oceanFraction;
			sky[cell] += vapor;
			evaporation[cell] = (float)(vapor * 1e6 / _areas[cell]);
			evaporationTotal += vapor;
		}

		var retainedSky = new double[count];
		var parcel = new double[count];
		var remainingDemand = new double[count];
		var transportPlans = _transport.PreparePlans(wind.Monthly, cancellation);
		var transportWork = _transport.CreateWorkspace();
		for (int month = 0; month < months; month++)
		{
			cancellation.ThrowIfCancellationRequested();
			for (int cell = 0; cell < count; cell++)
			{
				double demand = PotentialKm3(temperature[month][cell], cell, months);
				double lakeVapor = Math.Min(standing[cell], demand);
				standing[cell] -= lakeVapor;
				double afterLake = demand - lakeVapor;
				double soilVapor = Math.Min(land[cell], afterLake);
				land[cell] -= soilVapor;
				double vapor = lakeVapor + soilVapor;
				// 和取水时使用同一份余量，避免两笔蒸发相加后舍入到略大于需求。
				remainingDemand[cell] = afterLake - soilVapor;
				evaporation[cell] += (float)(vapor * 1e6 / _areas[cell]);
				evaporationTotal += vapor;
				parcel[cell] = sky[cell] / months + vapor;
			}
			precipitation[month] = new float[count];
			_transport.Move(transportPlans[month], parcel, 1, transportWork, cancellation, condensationWeights?[month]);
			var carried = transportWork.Carried;
			for (int cell = 0; cell < count; cell++)
			{
				double requested = rain[month][cell] * _areas[cell] / 1e6;
				double capacityMm = Math.Clamp((temperature[month][cell] + 20) * 1.5, MinimumSkyCapacityMm, MaximumSkyCapacityMm);
				double capacity = capacityMm * _areas[cell] / 1e6 / months;
				double falling = Math.Min(carried[cell], Math.Max(requested, carried[cell] - capacity));
				float mm = (float)(falling * 1e6 / _areas[cell]);
				if (mm * _areas[cell] / 1e6 > carried[cell]) mm = MathF.BitDecrement(mm);
				falling = mm * _areas[cell] / 1e6;
				precipitation[month][cell] = mm;
				double residual = carried[cell] - falling;
				retainedSky[cell] += residual;
				remainingDemand[cell] = Math.Min(remainingDemand[cell], Math.Max(0, capacity - residual));
				rainTotal += falling;
				if (heights[cell] <= sea) ocean += falling;
				else if (standing[cell] > 0) standing[cell] += falling;
				else land[cell] += falling;
			}
			discharge[month] = routing.Settle(months, land, groundwater, standing, runoff,
				remainingDemand, evaporation, retainedSky, ref evaporationTotal, ref ocean, cancellation);
		}
		var state = new PlanetWaterState(ocean, land, retainedSky, groundwater, standing);
		if (Math.Abs(state.TotalKm3 - source.TotalKm3) > Math.Max(1e-8, source.TotalKm3 * 1e-11))
			throw new InvalidOperationException("星球水量收支不守恒");
		return new(state, precipitation, evaporation, runoff, discharge, evaporationTotal, rainTotal);
	}

	PlanetWaterState Initialize(float[] heights, float sea)
	{
		var surface = new double[heights.Length];
		var sky = new double[heights.Length];
		double ocean = 0;
		for (int cell = 0; cell < heights.Length; cell++)
		{
			sky[cell] = InitialSkyMm * _areas[cell] / 1e6;
			if (heights[cell] <= sea) ocean += Math.Max(1, sea - heights[cell]) * _areas[cell] / 1000;
			else surface[cell] = SoilCapacityMm * (_areas[cell] / 1e6);
		}
		return new(ocean, surface, sky);
	}

	double PotentialKm3(float temperatureC, int cell, int samples)
		=> PotentialEvaporationMm * Math.Clamp((temperatureC + 10) / 40, 0, 1.5f) * _areas[cell] / (1e6 * samples);
}
