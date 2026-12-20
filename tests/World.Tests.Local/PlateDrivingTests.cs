using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class PlateDrivingTests
{
	internal static void GeneratedRotationUsesTectonicStep()
	{
		var plates = new[] { new Plate { PlateId = 0, Omega = new Godot.Vector3(0, -2, 0) },
			new Plate { PlateId = 1, Omega = Godot.Vector3.Zero } };
		var spec = new EvolutionSpec();
		var plan = WorldSculptingGeneration.BuildRotationPlan(plates, spec);
		Program.Near(plan[0].AngleRadians, .002, 1e-12, "默认十万年步长按每百万年角速度换算");
		Program.True(plan[0].Axis.Y == -1 && plan[1].AngleRadians == 0, "保留轴向与静止板块");
		spec.StepYears = 250000;
		spec.LegacyOmegaScaleRadPerMa = .03;
		var changed = WorldSculptingGeneration.BuildRotationPlan(plates, spec);
		Program.Near(changed[0].AngleRadians, .015, 1e-12, "自动驱动同时响应配置的步长和速度倍率");
	}

	internal static void SubCellMotionPreservesActiveBoundaries()
	{
		var sim = new WorldGenSimulation(2, 2);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var (plate, terrain) = sim.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(sim.Ball, plate, terrain, spec);
		var candidate = generation.PrepareNext(default);
		var facts = candidate.Presentation.Facts;
		var kinds = facts.BoundaryFields.EdgeKind;
		Program.True(kinds.Contains(BoundaryKind.Convergent) && kinds.Contains(BoundaryKind.Divergent),
			"不足一格的运动也能识别汇聚和张裂");
		var turns = candidate.Round.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId).Rotations;
		var plan = WorldSculptingGeneration.BuildRotationPlan(facts.Plates, spec.Evolution);
		foreach (var rotation in plan)
		{
			if (rotation.PlateId >= turns.Count || facts.Plates[rotation.PlateId].Omega.LengthSquared() == 0) continue;
			Program.True((PlateKinematics.TurnVector(rotation) - PlateKinematics.TurnVector(turns[rotation.PlateId])).Length() < 1e-8,
				"发布板块的角速度可还原当轮转角");
		}
	}

	static PlateRotation[] Turns(double amplitude)
	{
		var axis = new SpherePointD(0, 1, 0);
		return new[] { new PlateRotation(0, axis, amplitude), new PlateRotation(1, axis, -amplitude) };
	}

	static WorldSculptingState OceanWorld(Ball ball)
	{
		var plates = new[] { new SculptingPlateState(0, 3, new SpherePointD(1,0,0), RotationD.Identity),
			new SculptingPlateState(1, 3, new SpherePointD(-1,0,0), RotationD.Identity) };
		int n = ball.CellIds.Length;
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, ball.CellDirs.Select(p => p.X > 0 ? 0 : 1),
			Enumerable.Repeat(-2400f, n), Enumerable.Repeat(CrustType.Oceanic, n), Enumerable.Repeat(-1, n),
			Array.Empty<CrustProvince>(), plates.Select(p => p.Orientation), 0);
		return new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, plates, surface);
	}

	internal static void DiscreteTerritoriesAccumulateSmallTurns()
	{
		var ball = new Ball(1, 2);
		var initial = OceanWorld(ball);
		double step = .22 * SpatialScale.Of(ball).NeighborCenterKm / SphericalFbmNoise.WorldRadiusKm;
		WorldSculptingState Advance(WorldSculptingState state, int round, double angle)
		{
			var turns = Turns(angle);
			turns[1] = new PlateRotation(1, turns[0].Axis, angle);
			var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
				new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
					new PlateMovementModule(turns), new SculptingSurfaceTransportModule(ball, 2500, accumulatePlateMotion: true),
					new PlateMechanicsModule(ball, new EvolutionSpec()), new PlateTopologyModule(ball),
					new SculptingTerrainModule(ball, new TerrainSpec()) }, new PlateRoundTestSteps.TerrainComposer(ball));
			return pipeline.Prepare(state, round).Candidate;
		}
		var current = initial;
		for (int round = 1; round <= 4; round++) current = Advance(current, round, step);
		var cancelled = current;
		for (int round = 5; round <= 8; round++) cancelled = Advance(cancelled, round, -step);
		Program.True(initial.Surface.PlateOfCell.SequenceEqual(cancelled.Surface.PlateOfCell),
			"小幅往返不留下虚假的领地迁移");
		var moved = Advance(current, 5, step);
		var direct = Advance(initial, 1, 5 * step);
		Program.True(!initial.Surface.PlateOfCell.SequenceEqual(moved.Surface.PlateOfCell)
			&& direct.Surface.PlateOfCell.SequenceEqual(moved.Surface.PlateOfCell),
			"五次不足一格的共同旋转产生与累计角度相同的领地迁移");
		Program.True(moved.Surface.PlateOfCell.SequenceEqual(Advance(moved, 6, step).Surface.PlateOfCell),
			"已消费的离散转角不重复施加");
	}

	internal static void TerritoryChangeKeepsMaterialElevation()
	{
		var ball = new Ball(1, 2);
		var world = OceanWorld(ball);
		var owners = world.Surface.PlateOfCell;
		int n = owners.Count;
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners,
			owners.Select(p => p == 0 ? 4000f : 100f), Enumerable.Repeat(CrustType.Continental, n), new int[n],
			new[] { new CrustProvince(0, CrustType.Continental, 0, owners[0], n) }, world.Surface.SampledPlateOrientations, 0);
		double step = SpatialScale.Of(ball).NeighborCenterKm / SphericalFbmNoise.WorldRadiusKm;
		var axis = new SpherePointD(0, 1, 0);
		var pending = RotationOps.FromAxisAngle(axis, -.98 * step);
		var state = new WorldSculptingState(world.WorldId, ball.Res, ball.Radius, world.Plates, surface, null,
			SculptingModuleStates.Empty.With(new PlateCoverageState(new[] { pending, pending })));
		var plan = new[] { new PlateRotation(0, axis, .04 * step), new PlateRotation(1, axis, .04 * step) };
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
			new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
				new PlateMovementModule(plan), new SculptingSurfaceTransportModule(ball, 2500, accumulatePlateMotion: true),
				new PlateMechanicsModule(ball, new EvolutionSpec()), new PlateTopologyModule(ball),
				new SculptingTerrainModule(ball, new TerrainSpec()) }, new PlateRoundTestSteps.TerrainComposer(ball));
		var moved = pipeline.Prepare(state, 1).Candidate.Surface;
		var changed = Enumerable.Range(0, n).Where(i => owners[i] != moved.PlateOfCell[i]).ToArray();
		Program.True(changed.Length > 0 && changed.All(i => Math.Abs(moved.BaseHeightM[i] - surface.BaseHeightM[i]) < .01),
			"归属跨格时连续材料只移动了 4% 格距，交界高差不能整格跳变");
	}

	static WorldSculptingState ContinentalMarginWorld(Ball ball)
	{
		var world = OceanWorld(ball);
		var owners = world.Surface.PlateOfCell.ToArray();
		var land = Array.IndexOf(owners, 0);
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners, owners.Select(p => p == 0 ? 200f : -3000f),
			owners.Select(p => p == 0 ? CrustType.Continental : CrustType.Oceanic), owners.Select(p => -p),
			new[] { new CrustProvince(0, CrustType.Continental, land, 0, owners.Count(p => p == 0)) },
			world.Surface.SampledPlateOrientations, 0);
		return new WorldSculptingState(world.WorldId, ball.Res, ball.Radius, world.Plates, surface);
	}

	internal static void SubductionTransfersOnlyConvergingBedrock()
	{
		var ball = new Ball(2, 2);
		var state = ContinentalMarginWorld(ball);
		var owners = state.Surface.PlateOfCell;
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var cells = Enumerable.Range(0, areas.Length).ToArray();
		int coast = cells.First(i => owners[i] == 0 && ball.CellDirs[i].Z < -.9f
			&& ball.CellNeighbors[i].Any(j => owners[j] == 1));
		int ocean = ball.CellNeighbors[coast].First(i => owners[i] == 1);
		var donors = cells.Select(i => owners[i] == 0 ? i : -1).ToArray();
		var original = cells.Select(i => owners[i] == 0 ? new ContinentalCrustColumn(areas[i], 35 * areas[i], 0, 7, 3)
			: new ContinentalCrustColumn(0, 0, -1)).ToArray();
		ContinentalCrustColumn[] Transfer(double turn, double overlap)
		{
			var data = new WorldSculptingRoundData<WorldSculptingState, WorldSculptingModuleOutput>(state, new WorldSculptingRound(1));
			var drive = new PlateMovementModule(Turns(turn));
			data.BeginModule(drive.Id, Array.Empty<string>());
			drive.Execute(data, default);
			data.CloseModule();
			var movement = data.Read<PlateMovementResult>(drive.Id);
			var covered = areas.ToArray();
			covered[coast] += areas[coast] * overlap;
			var model = new SubductionShortening(ball, movement, areas);
			// 同一个目标格的两份洋壳来料共用一个重叠面积上限。
			model.RecordOceanFootprint(coast, ocean, coast, .2 * areas[coast]);
			model.RecordOceanFootprint(coast, ocean, coast, .2 * areas[coast]);
			var columns = original.ToArray();
			model.TransferBedrock(columns, donors, covered, default);
			return columns;
		}
		Program.True(Transfer(-.001, .1).SequenceEqual(original) && Transfer(0, .1).SequenceEqual(original)
			&& Transfer(.001, 0).SequenceEqual(original), "张开、静止及无足迹重叠时没有俯冲增厚");
		var moved = Transfer(.001, .1);
		double removed = original[coast].AreaKm2 - moved[coast].AreaKm2;
		Program.True(removed > 0 && removed <= areas[coast] * .1, "上盘缩短不超过本轮实际重叠量");
		Program.Near(original[coast].VolumeKm3 - moved[coast].VolumeKm3, 35 * removed, 1e-7, "按供给侧实际壳厚搬运基岩");
		Program.Near(moved.Sum(c => c.VolumeKm3) / original.Sum(c => c.VolumeKm3), 1, 1e-12, "上盘叠覆守恒基岩");
		Program.True(cells.All(i => moved[i].SedimentKm3 == original[i].SedimentKm3 && moved[i].ErodedBedrockKm3 == original[i].ErodedBedrockKm3
			&& (owners[i] == 0 || moved[i] == original[i])), "俯冲不改变沉积和卸载历史，不把基岩送往下盘");
	}

	internal static void SubductionBuildsErodibleRoots()
	{
		var ball = new Ball(2, 2);
		var initial = ContinentalMarginWorld(ball);
		var material = new EvolutionSpec();
		var turns = Turns(.001);
		turns[0] = Turns(0)[0];
		var drive = new PlateMovementModule(turns, ball, material);
		var stop = new PlateMovementModule(Turns(0), ball, material);
		var transport = new SculptingSurfaceTransportModule(ball, 3000, material, true);
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var cells = Enumerable.Range(0, areas.Length).ToArray();
		double original = cells.Where(i => initial.Surface.PlateOfCell[i] == 0).Sum(i => areas[i]) * 35;
		var state = initial;
		double early = 0, active = 0;
		// 只跑运动和搬运。即使不调用活动地形投影，也应形成有基岩库存的山根。
		for (int round = 1; round <= 25; round++)
		{
			var data = new WorldSculptingRoundData<WorldSculptingState, WorldSculptingModuleOutput>(
				state, new WorldSculptingRound(round));
			data.BeginModule(drive.Id, Array.Empty<string>());
			(round <= 20 ? drive : stop).Execute(data, default);
			data.CloseModule();
			data.BeginModule(transport.Id, new[] { drive.Id });
			transport.Execute(data, default);
			data.CloseModule();
			var surface = data.Read<SculptingSurfaceTransportModule.Result>(transport.Id).Surface;
			var columns = surface.ContinentalCrust;
			Program.Near(columns.Sum(c => c.VolumeKm3) / original, 1, 1e-10, "洋壳下插不凭空增加陆壳");
			Program.True(columns.All(c => c.VolumeKm3 >= 0 && c.AreaKm2 >= 0), "上盘库存非负");
			double rise = surface.HeightM.Max() - 200;
			if (round == 1)
			{
				early = rise;
				Program.True(early > 0 && cells.Where(i => ball.CellDirs[i].Z > .2f)
					.All(i => columns[i].ExcessThicknessKm(35, areas[i]) < 1e-6), "首轮只有收拢一侧增厚");
			}
			if (round == 20) active = rise;
			// 保留实际姿态，下一次按指定驱动或零驱动求解。
			var plates = initial.Plates.Select((p, i) => p.WithOrientation(surface.SampledPlateOrientations[i]));
			state = new WorldSculptingState(initial.WorldId, ball.Res, ball.Radius, plates, surface);
		}
		var stopped = state.Surface;
		int peak = cells.MaxBy(i => stopped.HeightM[i]);
		Program.True(active > 5 * early && stopped.HeightM[peak] - 200 > .5 * active
			&& stopped.ContinentalCrust[peak].VolumeKm3 > 35 * areas[peak]
			&& Math.Abs(stopped.BaseHeightM[peak] - 200) < .01, "停驱后山体仍由增厚陆壳支撑");
		var eroded = stopped.ContinentalCrust.ToArray();
		var heights = stopped.HeightM.ToArray();
		var erosion = new SculptingErosion(ball, new TerrainSpec { ErosionSteps = 1, ErosionDeposition = 0 }, material.StepYears);
		erosion.Apply(heights, eroded, 0, Enumerable.Repeat(1000f, cells.Length).ToArray(), default);
		Program.True(eroded[peak].VolumeKm3 < stopped.ContinentalCrust[peak].VolumeKm3
			&& heights[peak] < stopped.HeightM[peak] && eroded.Sum(c => c.SedimentKm3) > 0, "停驱后的山体可下切并形成沉积");
		Program.Near(eroded.Sum(c => c.SolidVolumeKm3) / original, 1, 1e-10, "侵蚀前后固体守恒");
	}

	internal static void ArcGrowthUsesFiniteMantle()
	{
		var ball = new Ball(2, 2);
		var state = ContinentalMarginWorld(ball);
		double Added(double rate, double available, double speed)
		{
			var spec = new EvolutionSpec { ArcVolcanicRateKmPerMa = rate, InitialMantleVolumeKm3 = available };
			var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
				new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
					new PlateMovementModule(Turns(speed)), new SculptingSurfaceTransportModule(ball, 2500, spec, true),
					new PlateMechanicsModule(ball, spec), new PlateTopologyModule(ball),
					new SculptingTerrainModule(ball, new TerrainSpec(), new PlateLoadFlexure(ball, spec), spec)
				}, new PlateRoundTestSteps.TerrainComposer(ball));
			var data = pipeline.Prepare(state, 1).Data;
			var terrain = data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId);
			var before = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId).Surface;
			double gain = 0;
			for (int i = 0; i < before.CellCount; i++)
			{
				double delta = terrain.Surface.ContinentalCrust[i].VolumeKm3 - before.ContinentalCrust[i].VolumeKm3;
				Program.True(delta >= 0 && (delta == 0 || before.CrustTypes[i] == CrustType.Continental), "岩浆只进入陆壳上盘");
				gain += delta;
			}
			Program.Near(gain, terrain.AddedKm3, 1e-5, "地幔供给等于实际基岩增量");
			return gain;
		}
		Program.Near(Added(.01, 1, .0002), 1, 1e-5, "库存不足时按比例供给");
		Program.Near(Added(.01, 0, .0002) + Added(0, 100, .0002) + Added(.01, 100, 0), 0, 0,
			"地幔耗尽、关闭增生或停止汇聚均无新增岩石");
	}

	internal static void SubductionReliefUsesCurrentSpeed()
	{
		var ball = new Ball(2, 2);
		var state = ContinentalMarginWorld(ball);
		var owners = state.Surface.PlateOfCell;
		var material = new EvolutionSpec();
		float Arc(double turn)
		{
			var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
				new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
					new PlateMovementModule(Turns(turn)), new SculptingSurfaceTransportModule(ball, 2500, material, true),
					new PlateMechanicsModule(ball, material), new PlateTopologyModule(ball),
					new SculptingTerrainModule(ball, new TerrainSpec(), new PlateLoadFlexure(ball, material), material)
				}, new PlateRoundTestSteps.TerrainComposer(ball));
			var prepared = pipeline.Prepare(state, 1);
			var transport = prepared.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			var shaped = prepared.Candidate.Surface;
			Program.True(transport.Contacts.All(c => c == SculptingCrustContact.None), "还未累积到离散接触");
			Program.True(shaped.BaseHeightM.Zip(transport.Surface.BaseHeightM, (a,b) => Math.Abs(a-b)).Max() < .01,
				"活动剖面不回写板块基底");
			var changes = shaped.HeightM.Zip(transport.Surface.HeightM, (a,b) => a-b).ToArray();
			if (turn > 0) Program.True(changes.Where((_,i) => owners[i] == 1).Min() < -1, "俯冲下盘有海沟");
			return changes.Where((_,i) => owners[i] == 0).Max();
		}
		float slower = Arc(.0001), faster = Arc(.0002);
		Program.True(slower > 1 && faster > 1.5 * slower && Arc(0) == 0, "汇聚加快则陆弧增强，停下无残留");
	}

	internal static void BackgroundRestoresRelativeMotion()
	{
		var ball = new Ball(1, 2);
		var state = OceanWorld(ball);
		var drive = new PlateDrivingField(ball, state.Surface, Turns(.04), new EvolutionSpec());
		var stopped = Turns(0);
		drive.Apply(state, stopped, default);
		var delta = PlateKinematics.TurnVector(stopped[0]) - PlateKinematics.TurnVector(stopped[1]);
		Program.True(delta.Y > 0 && delta.Y < .08 && delta.X == 0 && delta.Z == 0,
			"静止板块逐步响应背景牵引，不直接恢复初始速度");
		var coRotation = Turns(.04);
		coRotation[1] = new PlateRotation(1, coRotation[0].Axis, .04);
		var uniform = new PlateDrivingField(ball, state.Surface, coRotation, new EvolutionSpec());
		var before = coRotation.ToArray();
		uniform.Apply(state, coRotation, default);
		Program.True(before.SequenceEqual(coRotation), "共同转动不制造相对运动");
	}

	internal static void OlderSlabDrivesConvergence()
	{
		var ball = new Ball(2, 2);
		var state = OceanWorld(ball);
		var drive = new PlateDrivingField(ball, state.Surface, Turns(.04), new EvolutionSpec());
		float Response(double age)
		{
			var columns = state.Surface.PlateOfCell.Select(id => new OceanThermalState.Column(id == 0 ? age : 0, 0)).ToArray();
			var source = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, state.Surface, null,
				SculptingModuleStates.Empty.With(new OceanThermalState(columns)));
			var turns = Turns(.04);
			drive.Apply(source, turns, default);
			return (PlateKinematics.TurnVector(turns[0]) - PlateKinematics.TurnVector(turns[1])).Y;
		}
		Program.Near(Response(0), .08, 1e-7, "零龄洋壳没有冷板牵引");
		Program.True(Response(100) > Response(10) && Response(10) > Response(0), "冷板牵引随洋龄增加");
		Program.Near(Response(200), Response(150), 1e-7, "牵引强度受冷却年龄限制");
	}

	internal static void OceanAgeFollowsTheSource()
	{
		var ball = new Ball(0, 2);
		var state = OceanWorld(ball);
		var spec = new EvolutionSpec { StepYears = 1_000_000, InitialOceanAgeMa = 9, MaxCoolingAgeMa = 11 };
		var cooling = new OceanCooling(spec);
		var samples = Enumerable.Range(0, ball.CellIds.Length).ToArray();
		var heights = state.Surface.HeightM.ToArray();
		samples[0] = -1;
		var initial = cooling.Advance(state, samples, state.Surface.CrustTypes, heights, default);
		Program.True(heights[0] == -2400 && initial.Columns[0].AgeMa == 0, "新洋底从零龄开始");
		Program.Near(heights[1], -2400 - 350 * (Math.Sqrt(10) - 3), .001, "初始洋底只扣参考年龄之后的沉降");
		state = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, state.Surface,
			null, SculptingModuleStates.Empty.With(initial));
		samples[0] = 1; samples[1] = 0;
		heights = state.Surface.BaseHeightM.ToArray();
		var next = cooling.Advance(state, samples, state.Surface.CrustTypes, heights, default);
		Program.Near(heights[1], -2750, .001, "新洋底沿采样来源移动并按平方根冷却");
		Program.Near(heights[0], -2400 - 350 * (Math.Sqrt(11) - 3), .001, "按总年龄差投影");
		Program.True(initial.Columns[0].AgeMa == 0 && next.Columns[1].AgeMa == 1, "候选洋龄不污染已提交来源");
		state = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, state.Surface,
			null, SculptingModuleStates.Empty.With(next));
		heights = state.Surface.BaseHeightM.ToArray();
		cooling.Advance(state, samples, state.Surface.CrustTypes, heights, default);
		Program.Near(heights[1], -2400 - 350 * (Math.Sqrt(11) - 3), .001, "达到冷却年龄上限后停止沉降");
	}

	internal static void OceanCollisionRetainsYoungerPlate()
	{
		var ball = new Ball(2, 2);
		var ocean = OceanWorld(ball);
		foreach (int younger in new[] { 0, 1 })
		{
			var age = new OceanThermalState(ocean.Surface.PlateOfCell.Select(id =>
				new OceanThermalState.Column(id == younger ? 10 : 80, 0)).ToArray());
			var state = new WorldSculptingState(ocean.WorldId, ball.Res, ball.Radius, ocean.Plates, ocean.Surface,
				null, SculptingModuleStates.Empty.With(age));
			var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
				new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
					new PlateMovementModule(Turns(.12)), new SculptingSurfaceTransportModule(ball, 2500),
					new PlateMechanicsModule(ball, new EvolutionSpec()), new PlateTopologyModule(ball),
					new SculptingTerrainModule(ball, new TerrainSpec()) }, new PlateRoundTestSteps.TerrainComposer(ball));
			var result = pipeline.Prepare(state, 1);
			var transport = result.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			var collisions = Enumerable.Range(0, ocean.Surface.CellCount)
				.Where(i => transport.Contacts[i] == SculptingCrustContact.OceanicCollision).ToArray();
			var committed = result.Candidate.ModuleStates.Find<OceanThermalState>();
			Program.True(collisions.Length > 0 && collisions.All(i => transport.ContactOwners[i] == younger
				&& Math.Abs(committed.Columns[i].AgeMa - 10.1) < 1e-7), "洋洋碰撞保留年轻上盘及其洋龄");
			var surface = result.Candidate.Surface;
			Program.True(collisions.Any(i => surface.HeightM[i] > transport.Surface.HeightM[i])
				&& surface.BaseHeightM.Zip(transport.Surface.BaseHeightM, (a,b) => Math.Abs(a-b)).Max() < .001,
				"岛弧和洋脊随当轮接触投影，不在海床基底中累加");
		}
	}

	internal static void FlexureRedistributesLoadOnOnePlate()
	{
		var ball = new Ball(2, 2);
		var state = OceanWorld(ball);
		var owners = state.Surface.PlateOfCell;
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		int peak = Enumerable.Range(0, owners.Count).First(i => owners[i] == 0 && ball.CellNeighbors[i].Any(j => owners[j] == 1));
		SculptingSurfaceState Continent(double extra) => new(ball.Res, ball.CellIds, owners,
			new float[owners.Count], Enumerable.Repeat(CrustType.Continental, owners.Count), new int[owners.Count],
			new[] { new CrustProvince(0, CrustType.Continental, 0, owners[0], owners.Count) },
			state.Surface.SampledPlateOrientations, 0, new float[owners.Count],
			areas.Select((area,i) => new ContinentalCrustColumn(area, area * (35 + (i == peak ? extra : 0)), 0)).ToArray());
		var flexure = new PlateLoadFlexure(ball, new EvolutionSpec());
		var surface = Continent(15);
		var heights = surface.HeightM.ToArray();
		var correction = flexure.Apply(surface, heights, null, default);
		Program.True(heights[peak] > 0 && ball.CellNeighbors[peak].Any(i => heights[i] < 0), "局部负载由山前区域分担");
		Program.True(Enumerable.Range(0, owners.Count).Where(i => owners[i] == 1).All(i => heights[i] == 0),
			"挠曲不越过板块边界");
		Program.Near(heights.Select((h,i) => h * areas[i]).Sum() / areas[peak], 0, .01, "挠曲修正面积加权均值为零");
		Program.True(surface.WithHeights(heights, correction).BaseHeightM.All(h => h == 0), "可逆挠曲没有重复写回基底");
		Program.True(flexure.Apply(Continent(0), new float[owners.Count], null, default) == null, "卸载后挠曲消失");
	}
}
