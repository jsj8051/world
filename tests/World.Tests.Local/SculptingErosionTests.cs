using System;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class SculptingErosionTests
{
	static ContinentalCrustColumn[] Bedrock(Ball ball) => ball.CellIds.Select(id =>
	{
		double area = SpatialScale.ExactCellAreaKm2(id);
		return new ContinentalCrustColumn(area, area * 35, 0);
	}).ToArray();

	internal static void PassesUseFreshFlows()
	{
		var ball = new Ball(1, 2);
		var heights = ball.CellDirs.Select(v => 3000f * v.Z + 100f * v.X).ToArray();
		var columns = Bedrock(ball);
		var runoff = ball.CellDirs.Select(v => 800f + 400f * v.Y).ToArray();
		var reference = (float[])heights.Clone();
		var independent = (ContinentalCrustColumn[])columns.Clone();
		var single = new SculptingErosion(ball, new TerrainSpec { ErosionSteps = 1 }, 100_000);
		for (int i = 0; i < 4; i++) single.Apply(reference, independent, 0, runoff, default);
		new SculptingErosion(ball, new TerrainSpec { ErosionSteps = 4 }, 100_000)
			.Apply(heights, columns, 0, runoff, default);
		Program.True(columns.Any(c => c.ErodedBedrockKm3 > 0) && columns.Any(c => c.SedimentKm3 > 0),
			"测试地形同时发生剥蚀和沉积");
		Program.True(heights.SequenceEqual(reference) && columns.SequenceEqual(independent),
			"同一遍的径流、待处理支流和泥沙不遗留至下一遍");
	}

	internal static void IncisionUsesTectonicDuration()
	{
		var ball = new Ball(1, 2);
		var spec = new TerrainSpec { ErosionSteps = 1, ErosionDeposition = 0 };
		double Removed(long years)
		{
			var heights = Enumerable.Repeat(-1000f, ball.CellIds.Length).ToArray();
			heights[0] = 5000;
			var material = Bedrock(ball);
			new SculptingErosion(ball, spec, years).Apply(heights, material, 0,
				Enumerable.Repeat(1000f, heights.Length).ToArray(), default);
			return material[0].ErodedBedrockKm3;
		}
		double baseline = Removed(100_000);
		Program.True(baseline > 0, "有水且有落差才能测量下切量");
		Program.Near(Removed(50_000) / baseline, .5, 1e-10, "未触发落差上限时，步长减半会将下切体积减半");
	}

	internal static void SedimentOnOceanFloorMovesWithPlate()
	{
		var ball = new Ball(1, 2);
		int n = ball.CellIds.Length, origin = BallGeoIndex.CellAt(ball, Vector3.Right);
		var axis = new SpherePointD(0, 1, 0);
		var plate = new SculptingPlateState(0, 3, axis, RotationD.Identity);
		var columns = new ContinentalCrustColumn[n];
		columns[origin] = new(0, 0, -1, 500);
		var heights = Enumerable.Repeat(-2500f, n).ToArray();
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, new int[n], heights,
			Enumerable.Repeat(CrustType.Oceanic, n), Enumerable.Repeat(-1, n), Array.Empty<CrustProvince>(),
			new[] { RotationD.Identity }, 0, heights, columns);
		var state = new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, new[] { plate }, surface);
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
			new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
				new PlateMovementModule(new[] { new PlateRotation(0, axis, Math.PI) }),
				new SculptingSurfaceTransportModule(ball, 2500), new PlateMechanicsModule(ball, new EvolutionSpec()),
				new PlateTopologyModule(ball), new SculptingTerrainModule(ball, new TerrainSpec())
			}, new PlateRoundTestSteps.TerrainComposer(ball));
		var moved = pipeline.Prepare(state, 1).Candidate.Surface;
		Program.Near(moved.ContinentalCrust.Sum(c => c.SedimentKm3), 500, 1e-7, "洋底沉积物随足迹搬运且守恒");
		Program.True(moved.ContinentalCrust.Select((c,i) => c.SedimentKm3 == 0 || ball.CellDirs[i].X < -.8f).All(v => v)
			&& moved.ContinentalCrust.All(c => c.VolumeKm3 == 0 && c.AreaKm2 == 0)
			&& moved.CrustTypes.All(type => type == CrustType.Oceanic), "沉积层随板块转至对侧且没有变成陆壳");
	}

	internal static void SedimentIsRemobilizedBeforeBedrock()
	{
		var original = new ContinentalCrustColumn(1, 35, 0, 2);
		var shallow = original.Excavate(1.5);
		Program.True(shallow.VolumeKm3 == 35 && shallow.SedimentKm3 == .5 && shallow.ErodedBedrockKm3 == 0,
			"冲刷未穿透沉积层时保留基岩");
		var deep = shallow.Excavate(1);
		Program.True(deep.VolumeKm3 == 34.5 && deep.SedimentKm3 == 0 && deep.ErodedBedrockKm3 == .5,
			"累计剥蚀量只记首次移出的基岩");
		var ball = new Ball(1, 2);
		var heights = Enumerable.Repeat(-1000f, ball.CellIds.Length).ToArray();
		heights[0] = 500;
		var thin = new ContinentalCrustColumn[heights.Length];
		thin[0] = new(0, 0, -1, .001);
		var erosion = new SculptingErosion(ball, new TerrainSpec { ErosionSteps = 1, ErosionDeposition = 0 }, 100_000);
		erosion.Apply(heights, thin, 0, Enumerable.Repeat(1000f, heights.Length).ToArray(), default);
		Program.True(thin[0].SedimentKm3 == 0 && thin.All(column => column.VolumeKm3 == 0),
			"海岛只有薄沉积层时不能透支基岩库存");
		Program.Near(thin.Sum(c => c.SedimentKm3), .001, 1e-12, "有限沉积层全部转入下游");
	}

	internal static void UnloadingAndBurialAreProjectedOnce()
	{
		var ball = new Ball(1, 2);
		var spec = new EvolutionSpec { CoolingDepthMPerSqrtMa = 0 };
		var flexure = new PlateLoadFlexure(ball, spec);
		var owners = ball.CellDirs.Select(p => p.X >= 0 ? 0 : 1).ToArray();
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var land = Enumerable.Range(0, owners.Length).Where(i => owners[i] == 0).ToArray();
		var heights = owners.Select(p => p == 0 ? 1000f : -2500f).ToArray();
		var material = Bedrock(ball);
		for (int i = 0; i < owners.Length; i++)
			if (owners[i] == 1) material[i] = new(0, 0, -1);
		var axis = new SpherePointD(0, 1, 0);
		var plates = new[] { new SculptingPlateState(0, 3, axis, RotationD.Identity),
			new SculptingPlateState(1, 3, axis, RotationD.Identity) };
		var source = new SculptingSurfaceState(ball.Res, ball.CellIds, owners, heights,
			owners.Select(p => p == 0 ? CrustType.Continental : CrustType.Oceanic), owners.Select(p => -p),
			new[] { new CrustProvince(0, CrustType.Continental, land[0], 0, land.Length) },
			plates.Select(p => p.Orientation), 0, heights, material);
		double landArea = land.Sum(i => areas[i]);
		double depositKm = landArea / (areas.Sum() - landArea);
		var columns = material.Select((c,i) => owners[i] == 0 ? c.Excavate(areas[i])
			: c with { SedimentKm3 = areas[i] * depositKm }).ToArray();
		var balanced = flexure.ApplySurfaceExchange(source, columns, default);
		double support = 1000 * (1 - spec.ContinentalDensityKgM3 / spec.MantleDensityKgM3);
		for (int i = 0; i < owners.Length; i++)
			Program.Near(balanced.HeightM[i] - heights[i], owners[i] == 0 ? -support : depositKm * support,
				.002, "整板均匀卸载和沉积趋向局地均衡");
		Program.True(source.ContinentalCrust.All(c => c.SedimentKm3 == 0) && balanced.BaseHeightM.SequenceEqual(heights),
			"候选交换不改来源和板块基底");
		var state = new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, plates, balanced);
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
			new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
				new PlateMovementModule(plates.Select(p => new PlateRotation(p.PlateId, axis, 0))),
				new SculptingSurfaceTransportModule(ball, 2500, spec), new PlateMechanicsModule(ball, spec),
				new PlateTopologyModule(ball), new SculptingTerrainModule(ball, new TerrainSpec(), flexure, spec)
			}, new PlateRoundTestSteps.TerrainComposer(ball));
		var next = pipeline.Prepare(state, 1).Candidate.Surface;
		Program.True(next.HeightM.Zip(balanced.HeightM, (a,b) => Math.Abs(a-b)).Max() < .002,
			"静止、无新交换时重新投影不重复回弹或沉降");
	}

	internal static void RunoffErodesAndDepositsWithConservedVolume()
	{
		var ball = new Ball(2, 2);
		var spec = new TerrainSpec();
		var erosion = new SculptingErosion(ball, spec, 100_000);
		var heights = ball.CellDirs.Select(p => p.X > .5f ? 100 + 4000 * (p.X - .5f) : -1000f).ToArray();
		var initial = (float[])heights.Clone();
		var rain = Enumerable.Repeat(1000f, heights.Length).ToArray();
		var columns = Bedrock(ball);
		erosion.Apply(heights, columns, 0, rain, default);
		var repeated = (float[])initial.Clone();
		erosion.Apply(repeated, Bedrock(ball), 0, rain, default);
		Program.True(heights.SequenceEqual(repeated), "同轮侵蚀可复现");
		Program.True(heights.Where((h, i) => initial[i] > 0).Sum() < initial.Where(h => h > 0).Sum(),
			"有径流的山地降低");
		Program.True(heights.Where((h, i) => initial[i] < 0).Any(h => h > -1000), "海口接收上游泥沙");
		double eroded = 0, deposited = 0;
		for (int cell = 0; cell < heights.Length; cell++)
		{
			double change = (heights[cell] - (double)initial[cell]) * SpatialScale.ExactCellAreaKm2(ball.CellIds[cell]);
			if (change < 0) eroded -= change;
			else deposited += change;
		}
		Program.Near(deposited / eroded, 1, 1e-5, "实际格面积加权的侵蚀与沉积体积一致");
		Program.Near(columns.Sum(c => c.SedimentKm3) / columns.Sum(c => c.ErodedBedrockKm3), 1, 1e-12,
			"河道、洼地及海口的沉积总量等于剥蚀的基岩");
		for (int round = 0; round < 30; round++) erosion.Apply(heights, columns, 0, rain, default);
		Program.True(heights.Max() < repeated.Max(), "连续静止轮的老山逐渐降低");

		var dry = (float[])initial.Clone();
		erosion.Apply(dry, Bedrock(ball), 0, new float[dry.Length], default);
		Program.True(dry.SequenceEqual(initial), "无径流时保持地形");
		var disabled = (float[])initial.Clone();
		new SculptingErosion(ball, new TerrainSpec { ErosionSteps = 0 }, 100_000).Apply(disabled, Bedrock(ball), 0, rain, default);
		Program.True(disabled.SequenceEqual(initial), "侵蚀步数为零时保持地形");
	}

	internal static void CompleteRoundsPersistErosionAndClimateInput()
	{
		var spec = new WorldSpec { Seed = 42 };
		var sim = new WorldGenSimulation(1, 2);
		LegacyWorldGeneration.RunStatic(sim, spec);
		var facts = sim.Facts;
		float[] sourceHeights = (float[])facts.HeightM.Clone();
		var plan = facts.Plates.Select(p => new PlateRotation(p.PlateId, new SpherePointD(0, 1, 0), 0)).ToArray();
		var generation = new WorldSculptingGeneration(facts, spec, plan);
		var modules = new System.Collections.Generic.List<string>();
		var first = generation.PrepareNext(default, modules.Add);
		var terrain = first.Round.Data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId);
		var water = first.Round.Data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId).Water;
		ContinentalCrustColumn[] SedimentBudget(float[] runoff)
		{
			var columns = terrain.Surface.ContinentalCrust.ToArray();
			new SculptingErosion(sim.Ball, spec.Terrain, spec.Evolution.StepYears)
				.Apply(terrain.Surface.HeightM.ToArray(), columns, facts.SeaLevelM, runoff, default);
			return columns;
		}
		var expected = SedimentBudget(water.RunoffMm);
		Program.True(expected.SequenceEqual(first.Round.Candidate.Surface.ContinentalCrust)
			&& !first.Presentation.Facts.HeightM.SequenceEqual(sourceHeights), "首轮直接使用本轮结算径流，并发布侵蚀后的地形");
		Program.True(!SedimentBudget(facts.PrecipitationMm).SequenceEqual(expected), "不能用来源降水替代本轮径流");
		Program.True(modules.IndexOf("water.cycle") < modules.IndexOf("surface.erosion")
			&& modules.IndexOf("surface.erosion") < modules.IndexOf("hydrology"),
			"先结算本轮水流和蓄水，再侵蚀，最后更新完整水文投影");
		var eroded = first.Round.Data.Read<SculptingErosionModule.Result>(SculptingErosionModule.ModuleId);
		Program.True(ReferenceEquals(first.Round.Candidate.ModuleStates.Find<PlanetWaterState>(), eroded.Water)
			&& eroded.Terrain.HeightM.SequenceEqual(first.Presentation.Terrain.HeightM),
			"提交最终地形及地形改变后保守调整的水库存");
		var repeat = generation.PrepareNext(default);
		Program.True(repeat.Round.Candidate.Surface.HeightM.SequenceEqual(first.Round.Candidate.Surface.HeightM)
			&& facts.HeightM.SequenceEqual(sourceHeights), "未提交轮重试可复现且来源地形保持冻结");
		generation.Commit(first);
		var second = generation.PrepareNext(default);
		Program.True(!second.Presentation.Facts.HeightM.SequenceEqual(first.Presentation.Facts.HeightM)
			&& ReferenceEquals(second.Round.Source, first.Round.Candidate), "静止板块的下一轮继续消费已侵蚀基底");
	}

	internal static void ChangedLakeCapacityDisplacesStoredWaterWithoutAnotherWaterYear()
	{
		var ball = new Ball(1, 2);
		int count = ball.CellIds.Length, bottom = 0, bank = ball.CellNeighbors[bottom][0];
		int sea = ball.CellNeighbors[bank].First(i => i != bottom && !ball.CellNeighbors[bottom].Contains(i));
		var heights = Enumerable.Repeat(100f, count).ToArray();
		heights[bottom] = 10.5f; heights[bank] = 11; heights[sea] = -1;
		double area = SpatialScale.ExactCellAreaKm2(ball.CellIds[bottom]);
		var standing = new double[count]; standing[bottom] = .8 * area / 1000;
		var sky = new double[count]; sky[bottom] = 2;
		var source = new PlanetWaterState(5, new double[count], sky, standingKm3: standing);
		var storage = new SurfaceWaterStorage(ball);
		var originalHeights = (float[])heights.Clone(); originalHeights[bottom] = 10;
		var originalRouting = new HydrologyRoutingPlan(ball, originalHeights, 0);
		var raisedRouting = new HydrologyRoutingPlan(ball, heights, 0);
		var retained = storage.Redistribute(source, originalHeights, originalRouting, heights, 0, raisedRouting, default);
		Program.Near(retained.StandingKm3[bottom], .5 * area / 1000, 1e-10, "湖底抬升后只保留新容量内的水");
		Program.Near(retained.OceanKm3 - source.OceanKm3, .3 * area / 1000, 1e-10, "被泥沙排出的水沿新地形下泄入海");
		Program.Near(retained.TotalKm3, source.TotalKm3, 1e-10, "地形变化不能增减星球水库存");
		Program.True(retained.SkyKm3.SequenceEqual(source.SkyKm3)
			&& retained.SoilKm3.SequenceEqual(source.SoilKm3)
			&& retained.GroundwaterKm3.SequenceEqual(source.GroundwaterKm3), "存水转移不重复执行蒸发、降雨、渗透和基流");
		var opened = (float[])heights.Clone(); opened[bottom] = 12;
		var drained = storage.Redistribute(retained, heights, raisedRouting, opened, 0, new HydrologyRoutingPlan(ball, opened, 0), default);
		Program.True(drained.StandingKm3.All(v => v == 0), "湖盆填通后剩余水流向下游");
		Program.Near(drained.TotalKm3, source.TotalKm3, 1e-10, "湖盆消失后水量仍守恒");
		Program.Near(source.StandingKm3[bottom], standing[bottom], 1e-10, "来源水库存保持冻结");
		standing[bottom] = 1.2 * area / 1000;
		var receding = new PlanetWaterState(0, new double[count], sky, standingKm3: standing);
		var unchanged = storage.Redistribute(receding, originalHeights, originalRouting,
			originalHeights, 0, originalRouting, default);
		Program.True(unchanged.StandingKm3.SequenceEqual(receding.StandingKm3),
			"未改变的湖盆保留按有限退水时间尚未排出的水，不能瞬间排空岸缘上方库存");
		using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
		Program.Throws(() => storage.Redistribute(source, originalHeights, originalRouting, heights, 0, raisedRouting, cancellation.Token),
			"存水重分配响应取消且不污染来源");
	}

	internal static void ClosedBasinRetainsSediment()
	{
		var ball = new Ball(1, 2);
		int center = BallGeoIndex.CellAt(ball, Vector3.Right);
		var heights = Enumerable.Repeat(1800f, ball.CellIds.Length).ToArray();
		heights[center] = 500;
		var erosion = new SculptingErosion(ball, new TerrainSpec { ErosionSteps = 1 }, 100_000);
		var original = (float[])heights.Clone();
		erosion.Apply(heights, Bedrock(ball), 0, Enumerable.Repeat(1000f, heights.Length).ToArray(), default);
		Program.True(heights[center] > 500 && ball.CellNeighbors[center].All(cell => heights[cell] < 1800),
			"真实内流盆地接收周围山坡的泥沙");
		Program.True(heights[center] < heights.Max(), "一轮沉积保留盆地");
		using var canceled = new CancellationTokenSource();
		canceled.Cancel();
		Program.Throws(() => erosion.Apply(original, Bedrock(ball), 0, new float[heights.Length], canceled.Token),
			"取消的侵蚀应中止");
		Program.True(original[center] == 500, "取消不能污染输入地形");
	}
}
