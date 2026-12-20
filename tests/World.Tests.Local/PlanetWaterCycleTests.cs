using System;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

internal static class PlanetWaterCycleTests
{
	internal static void WindMovesFiniteWaterAndCannotCreateRain()
	{
		var ball = new Ball(2, 2);
		int n = ball.CellIds.Length;
		int sourceCell = BallGeoIndex.CellAt(ball, Vector3.Right);
		var sky = new double[n];
		sky[sourceCell] = 10;
		var source = new PlanetWaterState(0, new double[n], sky);
		var heights = Enumerable.Repeat(-1000f, n).ToArray();
		var cold = new[] { Enumerable.Repeat(-100f, n).ToArray() };
		var east = ball.CellDirs[sourceCell].Cross(Vector3.Up).Normalized();
		var forward = Run(east);
		var backward = Run(-east);
		var calm = Run(Vector3.Zero);
		int forwardPeak = Array.IndexOf(forward.Rain, forward.Rain.Max());
		int backwardPeak = Array.IndexOf(backward.Rain, backward.Rain.Max());
		Program.True(forwardPeak != backwardPeak
			&& (ball.CellDirs[forwardPeak] - ball.CellDirs[sourceCell]).Dot(east) > 0
			&& (ball.CellDirs[backwardPeak] - ball.CellDirs[sourceCell]).Dot(east) < 0,
			"风反转时同一份天空水落在相反下风侧");
		Program.True(calm.Rain[sourceCell] > 0 && calm.Rain.Count(v => v > 0) == 1, "无风时水留在原格降落");
		Program.Near(source.SkyKm3.Sum(), 10, 1e-12, "候选结算保持来源库存冻结");
		var again = Run(east);
		Program.True(again.Rain.SequenceEqual(forward.Rain), "同一轮重试确定");
		var dry = new PlanetWaterCycle(ball).Settle(new PlanetWaterState(0, new double[n], new double[n]),
			heights, 0, cold, Wind(Vector3.Zero), new[] { Enumerable.Repeat(1000f, n).ToArray() }, default,
			new HydrologyRoutingPlan(ball, heights, 0));
		Program.True(dry.PrecipitatedKm3 == 0 && dry.State.TotalKm3 == 0, "无水的星球不能凭空降雨");

		(float[] Rain, WaterCycleResult Result) Run(Vector3 direction)
		{
			var rain = new[] { Enumerable.Repeat(1_000_000f, n).ToArray() };
			var result = new PlanetWaterCycle(ball).Settle(source, heights, 0, cold, Wind(direction), rain, default,
				new HydrologyRoutingPlan(ball, heights, 0));
			Program.True(rain[0].All(v => v == 1_000_000f),
				"结算只能发布新的实际降水，输入降雨倾向保持冻结");
			Program.Near(result.State.TotalKm3, source.TotalKm3, 1e-10, "风搬运和降水均守恒");
			Program.Near(result.PrecipitatedKm3 + result.State.SkyKm3.Sum(), 10, 1e-10, "降雨从天空库存扣账");
			return (result.PrecipitationMm[0], result);
		}

		WindSet Wind(Vector3 direction)
		{
			var vectors = new Vector3[n];
			vectors[sourceCell] = direction;
			return new WindSet(WindKind.Low, new[] { vectors }, vectors, new float[n]);
		}
	}

	internal static void LakeAndSoilExhaustDemand()
	{
		var ball = new Ball(2, 2);
		int count = ball.CellIds.Length;
		var heights = Enumerable.Repeat(-100f, count).ToArray();
		var soil = new double[count];
		var lakes = new double[count];
		var vectors = new Vector3[count];
		// 每个有水的格子只提供一次蒸发。风将其吹离原格，原格不应再有河道蒸发。
		for (int i = 0; i < count; i += 3)
		{
			heights[i] = 100;
			double area = SpatialScale.ExactCellAreaKm2(ball.CellIds[i]);
			lakes[i] = 37 * area / 1e6;
			soil[i] = 140 * area / 1e6;
			vectors[i] = ball.CellDirs[i].Cross(Vector3.Up).Normalized();
		}
		var source = new PlanetWaterState(0, soil, new double[count], standingKm3: lakes);
		var wind = new WindSet(WindKind.Low, new[] { vectors }, vectors, new float[count]);
		var result = new PlanetWaterCycle(ball).Settle(source, heights, 0, new[] { Enumerable.Repeat(-6f, count).ToArray() },
			wind, new[] { new float[count] }, default, new HydrologyRoutingPlan(ball, heights, 0));
		Program.True(result.State.SkyKm3.All(v => v >= 0), "蒸发需求耗尽后天空库存保持非负");
		Program.Near(result.State.TotalKm3 / source.TotalKm3, 1, 1e-11, "两种蒸发来源共用有限库存");
	}

	internal static void FiniteOceanAndSeasonalWindsShareOneBudget()
	{
		var ball = new Ball(2, 2);
		int n = ball.CellIds.Length;
		int cell = BallGeoIndex.CellAt(ball, Vector3.Right);
		var sky = new double[n];
		sky[cell] = 5;
		var source = new PlanetWaterState(1e-6, new double[n], sky);
		var heights = Enumerable.Repeat(-1000f, n).ToArray();
		var warm = Enumerable.Repeat(30f, n).ToArray();
		var east = new Vector3[n];
		east[cell] = ball.CellDirs[cell].Cross(Vector3.Up).Normalized();
		var west = east.Select(v => -v).ToArray();
		var wind = new WindSet(WindKind.Low, new[] { east, west }, new Vector3[n], new float[n]);
		var rain = new[] { Enumerable.Repeat(1_000_000f, n).ToArray(), Enumerable.Repeat(1_000_000f, n).ToArray() };
		var result = new PlanetWaterCycle(ball).Settle(source, heights, 0, new[] { warm, warm }, wind, rain, default,
			new HydrologyRoutingPlan(ball, heights, 0));
		Program.True(result.EvaporatedKm3 <= source.OceanKm3 * (1 + 1e-10), "海洋蒸发不得超出有限库存");
		Program.Near(result.State.TotalKm3, source.TotalKm3, 1e-10, "季节样本合用一份星球水预算");
		rain = result.PrecipitationMm;
		int a = Array.IndexOf(rain[0], rain[0].Max()), b = Array.IndexOf(rain[1], rain[1].Max());
		Program.True(a != b && rain[0][a] > 0 && rain[1][b] > 0, "年平均风为零时两个反向季节仍向各自下风侧输水");

		var dryLand = Enumerable.Repeat(100f, n).ToArray();
		var change = new PlanetWaterCycle(ball).Settle(result.State, dryLand, 0, new[] { warm, warm }, wind,
			new[] { new float[n], new float[n] }, default, new HydrologyRoutingPlan(ball, dryLand, 0));
		Program.Near(change.State.TotalKm3, source.TotalKm3, 1e-10, "海陆地形变化保留星球水总量");
		using var canceled = new System.Threading.CancellationTokenSource();
		canceled.Cancel();
		Program.Throws(() => new PlanetWaterCycle(ball).Settle(source, heights, 0, new[] { warm, warm },
			wind, rain, canceled.Token, new HydrologyRoutingPlan(ball, heights, 0)), "取消结算必须终止");
		Program.Near(source.TotalKm3, 5.000001, 1e-12, "取消与重试保持来源库存");
	}

	internal static void TributariesCanDryOutAndResumeDownstream()
	{
		var ball = new Ball(1, 2);
		int n = ball.CellIds.Length, reach = 0;
		var neighbors = ball.CellNeighbors[reach];
		int sea = neighbors[0];
		int[] springs = neighbors.Where(i => i != sea && !ball.CellNeighbors[i].Contains(sea)).Take(2).ToArray();
		var heights = Enumerable.Repeat(100f, n).ToArray();
		foreach (int spring in springs) heights[spring] = 20;
		heights[reach] = 10;
		heights[sea] = -10;
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var routing = new MonthlySurfaceRouting(ball, areas, heights, 0, new HydrologyRoutingPlan(ball, heights, 0));
		var soil = new double[n];
		var groundwater = new double[n];
		var lake = new double[n];
		var runoff = new float[n];
		var vapor = new float[n];
		var sky = new double[n];
		double ocean = 0, evaporation = 0;
		foreach (int spring in springs)
		{
			soil[spring] = PlanetWaterCycle.SoilCapacityMm * (areas[spring] / 1e6);
			groundwater[spring] = 0.1 * areas[reach] / 1e6;
		}
		float[] Step() => routing.Settle(12, soil, groundwater, lake, runoff, new double[n], vapor,
			sky, ref evaporation, ref ocean, default);
		var dry = Step();
		Program.True(springs.Length == 2 && springs.All(i => dry[i] > 0) && dry[reach] == 0,
			"两个上游均来水，下游干河床能吸收全部过境水");
		Program.Near(groundwater[reach], 0.2 * areas[reach] / 1e6, 1e-10, "河床渗漏进入地下库存");
		soil[reach] = PlanetWaterCycle.SoilCapacityMm * (areas[reach] / 1e6);
		double stored = groundwater[reach];
		foreach (int spring in springs) groundwater[spring] = areas[spring] / 1e6;
		var wet = Step();
		double volume = stored + springs.Sum(i => areas[i] / 1e6);
		Program.Near(ocean, volume, 1e-10, "恢复出流后两条支流和地下水汇入海洋");
		Program.Near(wet[reach], volume * 1e9 / (365 * 86400d / 12), 1e-3, "当月断面流量使用 m³/s");
		Program.True(Step()[reach] == 0, "失去补给后同一河段能够再次自然断流");
	}

	internal static void DepressionStoresWaterAndSpillsIntoItsDownstreamReach()
	{
		var ball = new Ball(1, 2);
		int n = ball.CellIds.Length, bottom = 0, bank = ball.CellNeighbors[bottom][0];
		int sea = ball.CellNeighbors[bank].First(i => i != bottom && !ball.CellNeighbors[bottom].Contains(i));
		var heights = Enumerable.Repeat(100f, n).ToArray();
		heights[bottom] = 10;
		heights[bank] = 11;
		heights[sea] = -1;
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var routing = new MonthlySurfaceRouting(ball, areas, heights, 0, new HydrologyRoutingPlan(ball, heights, 0));
		var soil = areas.Select(a => PlanetWaterCycle.SoilCapacityMm * (a / 1e6)).ToArray();
		var groundwater = new double[n];
		var stored = new double[n];
		double capacity = areas[bottom] / 1000;
		stored[bottom] = capacity / 2;
		double ocean = 0, evaporation = 0;
		float[] Step() => routing.Settle(12, soil, groundwater, stored, new float[n], new double[n],
			new float[n], new double[n], ref evaporation, ref ocean, default);
		Program.True(Step()[bottom] == 0 && stored[bottom] == capacity / 2, "未满洼地留水至下月");
		stored[bottom] += capacity;
		var spill = Step();
		Program.True(stored[bottom] > capacity && ocean > 0, "湖面高于岸缘时开始溢流");
		Program.Near(stored[bottom] + ocean, 1.5 * capacity, 1e-8, "出湖水沿地表流入海洋");
		Program.True(spill[bottom] > 0 && spill[bank] == spill[bottom], "湖泊溢出成为下游河段的流量");
		float[] recession = Step();
		Program.True(recession[bank] > 0 && recession[bank] < spill[bank], "来水停止后湖泊仍以递减流量补给下游");
		Program.Near(stored[bottom] + ocean, 1.5 * capacity, 1e-8, "退水阶段的水量仍然守恒");
	}

	internal static void CompleteRoundsConservePlanetInventory()
	{
		var sim = new WorldGenSimulation(1, 2);
		var spec = new WorldSpec { Seed = 42 };
		var (plate, terrain) = sim.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(sim.Ball, plate, terrain, spec);
		double total = 0;
		for (int round = 1; round <= 20; round++)
		{
			var next = generation.PrepareNext(default);
			var forcing = next.Round.Data.Read<ClimateSculptingModule.Result>(ClimateSculptingModule.ModuleId).Value;
			var climate = next.Round.Data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId).Climate;
			Program.True(!ReferenceEquals(forcing.Precipitation, climate.Precipitation)
				&& next.Presentation.Facts.PrecipitationMm.SequenceEqual(climate.Precipitation.AnnualMm),
				"世界发布实际降水，气候倾向与结算快照独立");
			Program.True(forcing.Precipitation.AnnualMm.Select((value, i) =>
				Math.Abs(value - forcing.Precipitation.MonthlyMm.Sum(m => m[i]))).Max() < .01,
				"水循环不会破坏来源气候的年降水统计");
			var result = next.Round.Data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId).Water;
			if (round == 1) total = result.State.TotalKm3;
			Program.True(result.State.SkyKm3.Select((volume, cell) =>
				volume * 1e6 / SpatialScale.ExactCellAreaKm2(sim.Ball.CellIds[cell])).Max() <= 80.001,
				"天空超过近似容量的水必须凝结，不能跨轮无限积攒");
			Program.Near(result.State.TotalKm3 / total, 1, 1e-11, "每轮海洋、陆地、天空的总水量保持一致");
			if (round > 1)
			{
				double oldSky = next.Round.Source.ModuleStates.Find<PlanetWaterState>().SkyKm3.Sum();
				Program.Near((oldSky + result.EvaporatedKm3 - result.PrecipitatedKm3)
					- result.State.SkyKm3.Sum(), 0, 1e-7, "天空库存变化与蒸发降雨相符");
			}
			var hydro = next.Round.Data.Read<HydrologySculptingModule.Result>(HydrologySculptingModule.ModuleId).Value;
			var retained = next.Round.Candidate.ModuleStates.Find<PlanetWaterState>();
			Program.Near(hydro.Lakes.VolumeKm3.Sum(), retained.StandingKm3.Sum(), 1e-8, "湖泊投影侵蚀沉积后实际留存的水");
			Program.Near(retained.TotalKm3 / total, 1, 1e-11, "侵蚀后的存水转移保持星球库存守恒");
			Program.True(climate.Precipitation.AnnualMm.Select((rain, i) =>
				Math.Abs(rain - climate.Precipitation.MonthlyMm.Sum(m => m[i]))).Max() < .01,
				"守恒降水仍保持年量等于季节样本之和");
			generation.Commit(next);
		}
	}
}
