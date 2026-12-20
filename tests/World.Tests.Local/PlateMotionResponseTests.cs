using System;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class PlateMotionResponseTests
{
	internal static void BoundaryPressureRestoresThinnedCrust()
	{
		var ball = new Ball(1, 2);
		var mesh = new PlateMechanicalMesh(ball);
		var surface = State(ball).Surface;
		var partition = new PlateMechanicalPartition(mesh, surface.PlateOfCell, default);
		int rim = Array.IndexOf(partition.Boundary, true);
		int node = partition.NodeOfCell[rim];
		var columns = surface.ContinentalCrust.ToArray();
		columns[rim] = columns[rim] with { VolumeKm3 = columns[rim].VolumeKm3 * .75 };
		var thinned = surface.WithRedistributedRock(surface.HeightM.ToArray(), columns);
		var loads = PlateGravitationalLoading.Build(mesh, partition, thinned, new EvolutionSpec());
		var moment = new Vector3((float)loads[3 * node], (float)loads[3 * node + 1], (float)loads[3 * node + 2]);
		var inward = Vector3.Zero;
		foreach (int neighbor in ball.CellNeighbors[rim])
			if (surface.PlateOfCell[neighbor] == surface.PlateOfCell[rim])
				inward += ball.CellDirs[neighbor] - ball.CellDirs[rim];
		Program.True(moment.Cross(ball.CellDirs[rim]).Dot(inward) > 0, "边缘薄壳向板内回缩，避免继续拉伸");
		for (int axis = 0; axis < 3; axis++)
		{
			double net = 0;
			for (int i = 0; i < partition.Plates.Length; i++)
			{
				if (partition.Plates[i] == partition.Plates[node]) net += loads[3 * i + axis];
				else Program.Near(loads[3 * i + axis], 0, 0, "重力载荷不跨板界");
			}
			Program.Near(net, 0, 1e-12, "内部载荷不产生整板净力矩");
		}
		var uniform = PlateGravitationalLoading.Build(mesh, partition, State(ball, 28).Surface, new EvolutionSpec());
		Program.True(uniform.All(v => Math.Abs(v) < 1e-12), "等厚薄壳的自由边缘没有压力异常");
	}

	internal static void SharedShoreRespectsBreakupBudget()
	{
		var surface = State(new Ball(1, 2)).Surface;
		var columns = surface.ContinentalCrust.ToArray();
		columns[0] = new ContinentalCrustColumn(1, 20, 0, ErodedBedrockKm3: 5);
		columns[1] = new ContinentalCrustColumn(1, 19, 0);
		var openings = new SculptingCoverage.Opening?[4];
		openings[2] = openings[3] = new SculptingCoverage.Opening(0, 1, 1, 1, 1);
		var stretch = ContinentalExtension.Resolve(surface, new[] { 1d, 1, 1, 2 }, new[] { 1d, 1, 0, 0 },
			openings, new SculptingCrustContact[4], default);
		stretch.LimitShoreStrain(columns, 35, 20);
		Program.Near(stretch.ShoreStrain[0], .25, 1e-12, "剥蚀量还原后仍可伸展四分之一");
		Program.Near(stretch.ShoreStrain[1], 0, 0, "已断裂一岸不继续供给");
		var shares = stretch.Transfers.Where(t => t.Shore == 0).ToArray();
		Program.Near(shares[1].Strain / shares[0].Strain, 2, 1e-12, "多个缺口按未覆盖面积分摊");
		double total = columns[0].VolumeKm3 / (1 + stretch.ShoreStrain[0]);
		foreach (var share in shares)
		{
			var (area, volume) = share.Allocate(columns[0], stretch.ShoreStrain[0], 20);
			Program.Near(volume / area, 20, 1e-12, "不能用岸上累计剥蚀支撑新足迹");
			total += volume;
		}
		Program.Near(total, columns[0].VolumeKm3, 1e-12, "原足迹与两条裂谷的基岩体积守恒");
	}

	internal static void BreakupLeavesUnfilledSpace()
	{
		var ball = new Ball(2, 2);
		var state = State(ball, 17.5);
		var initial = state.Surface.ContinentalCrust;
		var axis = new SpherePointD(0, 1, 0);
		foreach (double angle in new[] { .002, .12 })
		{
			var turns = new[] { new PlateRotation(0, axis, angle), new PlateRotation(1, axis, -angle) };
			var moved = Transport(ball, state, new PlateMovementModule(turns));
			var columns = moved.Surface.ContinentalCrust;
			Program.True(columns.Zip(initial).Any(pair => pair.First.AreaKm2 < .999 * pair.Second.AreaKm2),
				"张开时已断裂陆壳留下未覆盖面积");
			Program.True(columns.All(c => c.VolumeKm3 >= 17.5 * c.AreaKm2 - 1e-6), "不能继续拉薄已断裂陆壳");
			Program.Near(columns.Sum(c => c.VolumeKm3) / initial.Sum(c => c.VolumeKm3), 1, 1e-10, "断裂前后基岩守恒");
			if (angle == .12)
				Program.True(Enumerable.Range(0, columns.Count).Any(i => moved.SampledCells[i] < 0
					&& columns[i].AreaKm2 == 0 && moved.Contacts[i] == SculptingCrustContact.OceanSpreading
					&& moved.Surface.CrustTypes[i] == CrustType.Oceanic && moved.Surface.HeightM[i] < 0),
					"无陆壳支持的完整缺口转为洋底");
		}
	}

	internal static void RiftStrainStaysOnItsOwnSide()
	{
		var ball = new Ball(4, 2);
		var surface = State(ball).Surface;
		var columns = surface.ContinentalCrust.ToArray();
		var areas = columns.Select(c => c.AreaKm2).ToArray();
		var expansion = Enumerable.Repeat(1d, columns.Length).ToArray();
		var openings = new SculptingCoverage.Opening?[columns.Length];
		var plates = surface.PlateOfCell;
		int axis = Enumerable.Range(0, columns.Length).First(i => plates[i] == 0
			&& ball.CellNeighbors[i].Any(n => plates[n] == 1)
			&& ball.CellNeighbors[i].Count(n => plates[n] == 0) >= 3);
		int gap = ball.CellNeighbors[axis].First(n => plates[n] == 0);
		openings[gap] = new SculptingCoverage.Opening(axis, gap, 1, 1, 1);
		// 原本厚 30 km 的陆壳本轮再拉薄至 27 km，最多只能分摊 3 km。
		columns[axis] = columns[axis] with { VolumeKm3 = 27 * areas[axis], SedimentKm3 = 7, ErodedBedrockKm3 = 8 };
		expansion[axis] = 30d / 27;
		var before = columns.ToArray();
		ContinentalRiftStrain.Distribute(ball, surface, columns, areas, 35, expansion, openings, default);
		double thickness = columns[axis].VolumeKm3 / areas[axis];
		Program.True(thickness > 27 && thickness <= 30 && ball.CellNeighbors[axis].Any(n => columns[n].VolumeKm3 < before[n].VolumeKm3),
			"新增伸展由邻格共同分担，已有盆地保留");
		Program.Near(columns.Sum(c => c.VolumeKm3) / before.Sum(c => c.VolumeKm3), 1, 1e-12, "陆壳基岩体积守恒");
		Program.True(columns[gap] == before[gap] && Enumerable.Range(0, columns.Length).All(i =>
			columns[i].VolumeKm3 > 0 && (plates[i] == 0 || columns[i] == before[i])
			&& (columns[i] with { VolumeKm3 = before[i].VolumeKm3 }) == before[i]),
			"伸展不穿过板界或新裂口，不移动沉积、剥蚀记录和陆壳足迹");
		expansion[axis] = 1;
		var stopped = columns.ToArray();
		ContinentalRiftStrain.Distribute(ball, surface, columns, areas, 35, expansion, openings, default);
		Program.True(columns.SequenceEqual(stopped), "停伸后不能重复分摊旧盆地");
	}

	internal static void SubCellExtensionBalancesContraction()
	{
		var ball = new Ball(2, 2);
		var state = State(ball);
		var initial = state.Surface.ContinentalCrust;
		var axis = new SpherePointD(0, 1, 0);
		double previousDeficit = 0;
		foreach (double angle in new[] { .002, .01, .02, .03 })
		{
			var turns = new[] { new PlateRotation(0, axis, angle), new PlateRotation(1, axis, -angle) };
			var result = Transport(ball, state, new PlateMovementModule(turns, ball, new EvolutionSpec()));
			var surface = result.Surface;
			Program.True(result.SampledCells.All(cell => cell >= 0), "本例没有整格空洞");
			if (angle == .01)
			{
				var prescribed = Transport(ball, state, new PlateMovementModule(turns));
				Program.True(prescribed.SampledCells.All(cell => cell >= 0), "直接施加位移时也没有整格空洞");
				AssertSampledRiftSubsides(prescribed);
				Program.True(result.Coverage.Openings.All(opening => !opening.HasValue)
					&& surface.ContinentalCrust.Any(c => c.VolumeKm3 < 35 * c.AreaKm2),
					"完整陆壳受拉时，离散裂口形成前已经出现连续减薄");
			}
			if (angle == .03) AssertSampledRiftSubsides(result);
			double roots = 0, deficit = 0;
			for (int i = 0; i < surface.CellCount; i++)
			{
				var column = surface.ContinentalCrust[i];
				Program.Near(column.AreaKm2 / initial[i].AreaKm2, 1, 1e-8, "连续全陆壳薄片无亚格漏失");
				double anomaly = column.VolumeKm3 / 35 - column.AreaKm2;
				roots += Math.Max(0, anomaly);
				deficit += Math.Max(0, -anomaly);
			}
			Program.Near(deficit / roots, 1, 1e-7, "封闭陆壳球体汇聚和伸展的等效面积相抵");
			Program.True(deficit > previousDeficit && surface.HeightM.Max() > 240 && surface.HeightM.Min() < 240,
				"不足一个格距时伸展也随相对位移增长");
			previousDeficit = deficit;
		}
	}

	static void AssertSampledRiftSubsides(SculptingSurfaceTransportModule.Result result)
	{
		Program.True(Enumerable.Range(0, result.Surface.CellCount).Any(i => result.Coverage.Openings[i].HasValue
			&& result.Contacts[i] == SculptingCrustContact.ContinentalStretch && result.Surface.HeightM[i] < 240),
			"有地表采样的张开格也能拉伸沉降");
	}

	internal static void IsostasyUsesCurrentThicknessOnce()
	{
		var ball = new Ball(1, 2);
		var state = State(ball, 17.5);
		var axis = new SpherePointD(0, 1, 0);
		var stopped = new[] { new PlateRotation(0, axis, 0), new PlateRotation(1, axis, 0) };
		double expected = 240 - 17.5 * new EvolutionSpec().IsostaticMetersPerKm(CrustType.Continental);
		for (int step = 0; step < 3; step++)
		{
			var surface = Transport(ball, state, new PlateMovementModule(stopped, ball, new EvolutionSpec())).Surface;
			Program.True(surface.HeightM.All(h => Math.Abs(h - expected) < .001) && surface.BaseHeightM.All(h => h == 240),
				"减薄按当前负浮力异常沉降，不累计写入基底");
			state = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, surface);
		}
		var coast = new ContinentalCrustColumn(25, 25 * 35, 0);
		Program.Near(coast.ThicknessAnomalyKm(35, 100), 0, 0, "正常厚度的部分陆壳覆盖不引起沉降");
	}

	static SculptingSurfaceTransportModule.Result Transport(Ball ball, WorldSculptingState state, PlateMovementModule movement)
	{
		var data = new WorldSculptingRoundData<WorldSculptingState, WorldSculptingModuleOutput>(state, new WorldSculptingRound(1));
		var spec = new EvolutionSpec();
		data.BeginModule(PlateMovementModule.ModuleId, Array.Empty<string>());
		movement.Execute(data, default);
		data.CloseModule();
		data.BeginModule(SculptingSurfaceTransportModule.ModuleId, new[] { PlateMovementModule.ModuleId });
		new SculptingSurfaceTransportModule(ball, 3000, spec).Execute(data, default);
		data.CloseModule();
		return data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
	}

	internal static void DirectionalEquilibriumPreservesFreeSliding()
	{
		double n = 1 / Math.Sqrt(2);
		var builder = new SparseQuadraticBuilder(Enumerable.Repeat(1d, 6).ToArray());
		builder.AddOuterProduct(2, [0, 1, 3, 4], [n, n, -n, -n]);
		var system = builder.Build(SparseQuadraticSystem.Preconditioner.IncompleteLDL);
		var solution = new double[6];
		var result = system.Solve(new[] { -2*n, -2*n, 3d, 2*n, 2*n, -3d }, solution, 64, 1e-10, default);
		Program.True(result.Converged && result.RelativeResidual < 1e-10, "方向接触满足实际平衡残差");
		Program.Near(solution[0], -.4*n, 1e-9, "法向压力平衡的解析解");
		Program.Near(solution[1], -.4*n, 1e-9, "方向耦合保留两个分量");
		Program.Near(solution[2], 3, 1e-9, "接触不阻碍切向滑动");
		Program.Near(solution[5], -3, 1e-9, "另一侧切向独立");
		using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
		Program.Throws(() => system.Solve(new double[6], solution, 64, 1e-8, cancellation.Token), "取消优先于零载荷返回");
	}

	internal static void CommonRotationAndOceanicContactsRemainUnconstrained()
	{
		var ball = new Ball(1, 2); var state = State(ball);
		var solver = new PlateMotionSolver(ball, new EvolutionSpec());
		var axis = new SpherePointD(0, 1, 0);
		Program.True(solver.Solve(state, new[] { new PlateRotation(0, axis, .04), new PlateRotation(1, axis, .04) }, default) == null,
			"共同刚体旋转没有接触阻力或伪变形");
		var ocean = new SculptingSurfaceState(ball.Res, ball.CellIds, state.Surface.PlateOfCell,
			Enumerable.Repeat(-3000f, state.Surface.CellCount), Enumerable.Repeat(CrustType.Oceanic, state.Surface.CellCount),
			Enumerable.Repeat(-1, state.Surface.CellCount), Array.Empty<CrustProvince>(), state.Surface.SampledPlateOrientations, 0);
		var oceanState = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, ocean);
		Program.True(solver.Solve(oceanState, Driving(), default) == null, "允许洋壳俯冲，不套用陆陆碰撞阻力");
	}

	internal static void ContinentalTensionRequiresConnectedCrust()
	{
		var ball = new Ball(2, 2);
		var state = State(ball);
		var owners = state.Surface.PlateOfCell;
		// 只保留 Z 为正的张开侧陆壳，避免另一侧碰撞带来的间接减速。
		var types = ball.CellDirs.Select(p => p.Z > .1f ? CrustType.Continental : CrustType.Oceanic).ToArray();
		int seed = Array.IndexOf(types, CrustType.Continental);
		var province = new CrustProvince(0, CrustType.Continental, seed, owners[seed], types.Count(t => t == CrustType.Continental));
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners,
			types.Select(t => t == CrustType.Continental ? 240f : -3000f), types,
			types.Select(t => t == CrustType.Continental ? 0 : -1), new[] { province }, state.Surface.SampledPlateOrientations, 0);
		var solver = new PlateMotionSolver(ball, new EvolutionSpec());
		var opening = Driving();
		var closing = opening.Select(t => new PlateRotation(t.PlateId, t.Axis, -t.AngleRadians)).ToArray();
		var intact = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, surface);
		var pulled = solver.Solve(intact, opening, default);
		var pushed = solver.Solve(intact, closing, default);
		Program.True(pulled != null && pulled.HasLocalDeformation && pushed != null, "单独张开也向板内传力");
		Program.True(pulled.NodeTurns.Zip(pushed.NodeTurns).All(pair => (pair.First + pair.Second).Length() < 1e-6),
			"完整等厚陆壳在反向驱动下具有对称的法向响应");

		var damage = new PlateDamageState(owners.Select(owner => owner == 0 ? PlateMaterialFailure.FailureDamage : 0f));
		var failed = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, state.Plates, surface, null,
			SculptingModuleStates.Empty.With(damage));
		var separated = solver.Solve(failed, opening, default);
		Program.True(separated == null || Enumerable.Range(0, owners.Count).All(i =>
			separated.NodeTurns[separated.NodeOfCell[i]].DistanceTo(PlateKinematics.TurnVector(opening[owners[i]])) < 1e-7),
			"一岸断裂后不再牵制张开");
		Program.True(solver.Solve(failed, closing, default)?.HasLocalDeformation == true, "断裂后重新挤压仍受阻");
	}

	internal static void RiftWeakeningDistinguishesErosionFromExtension()
	{
		var ball = new Ball(1, 2);
		var spec = new EvolutionSpec();
		var surface = State(ball).Surface;
		var columns = surface.ContinentalCrust.ToArray();
		var rock = columns[0].VolumeKm3;
		columns[0] = columns[0] with { VolumeKm3 = rock / 2, ErodedBedrockKm3 = rock / 2 };
		columns[1] = columns[1] with { VolumeKm3 = columns[1].VolumeKm3 / 1.5 };
		columns[2] = columns[2] with { VolumeKm3 = columns[2].VolumeKm3 / 2 };
		var changed = surface.WithRedistributedRock(surface.HeightM.ToArray(), columns);
		Program.Near(PlateMaterialFailure.TensileContinuity(changed, 0, spec, 0), 1, 1e-10, "剥蚀本身不会造成拉断");
		Program.Near(PlateMaterialFailure.TensileContinuity(changed, 1, spec, 0), .5, 1e-10, "伸展削弱拉力传递");
		Program.Near(PlateMaterialFailure.TensileContinuity(changed, 1, spec, .45f), .25, 1e-7, "材料损伤继续削弱拉力");
		Program.Near(PlateMaterialFailure.TensileContinuity(changed, 2, spec, 0), 0, 1e-10, "达到裂解应变后释放拉力");
	}

	internal static void ContinentalContactChangesMotionBeforeTransport()
	{
		var ball = new Ball(2, 2); var state = State(ball); var driving = Driving();
		var solver = new PlateMotionSolver(ball, new EvolutionSpec());
		var actual = solver.Solve(state, driving, default);
		Program.True(actual != null && actual.HasLocalDeformation, "大陆汇聚同时产生整体响应和内部变形");
		double before = Closing(ball, state, null, driving), after = Closing(ball, state, actual, driving);
		Console.WriteLine($"  大陆碰撞法向汇聚 {before:F5} → {after:F5} rad/round");
		Program.True(after > 0 && after < .5 * before, "接触阻力减少汇聚，仍允许有限缩短增厚");
		Program.True(actual.NodeTurns.Any(turn => Math.Abs(turn.Y) < .03f)
			&& actual.NodeTurns.Any(turn => Math.Abs(turn.Y) > .03f), "局部速度不同于整板统一乘系数");
		var repeated = solver.Solve(state, driving, default);
		Program.True(actual.NodeTurns.SequenceEqual(repeated.NodeTurns), "重试运动求解保持确定性");
		Program.True(state.Plates.All(plate => ReferenceEquals(plate.Orientation, RotationD.Identity))
			&& state.Surface.HeightM.All(height => height == 240), "响应候选不修改来源世界");
		using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
		Program.Throws(() => solver.Solve(state, driving, cancellation.Token), "响应求解支持取消");
	}

	internal static void InteriorThinningRequiresDifferentialMotion()
	{
		var ball = new Ball(2, 2);
		var state = State(ball);
		var owners = state.Surface.PlateOfCell;
		var spec = new EvolutionSpec();
		var plan = Driving().Select(t => new PlateRotation(t.PlateId, t.Axis, t.AngleRadians / 40)).ToArray();
		var motion = new PlateMotionSolver(ball, spec).Solve(state, plan, default);
		var resolved = Transport(ball, state, new PlateMovementModule(plan, ball, spec));
		var rigid = Transport(ball, state, new PlateMovementModule(motion.MeanRotations));
		// 两次运动的整板转角相同。排除接触两岸与邻格，避免把边界足迹空缺算成板内形变。
		var distance = LandMaskOps.HopsFrom(ball, i => ball.CellNeighbors[i].Any(j => owners[i] != owners[j]));
		double stretched = 0, rigidError = 0;
		for (int i = 0; i < owners.Count; i++)
		{
			if (distance[i] < 2) continue;
			double area = state.Surface.ContinentalCrust[i].AreaKm2;
			stretched += Math.Max(0, -resolved.Surface.ContinentalCrust[i].ThicknessAnomalyKm(spec.InitialContinentalThicknessKm, area)) * area;
			rigidError += Math.Abs(rigid.Surface.ContinentalCrust[i].ThicknessAnomalyKm(spec.InitialContinentalThicknessKm, area)) * area;
		}
		Program.True(stretched > 0 && rigidError < stretched * 1e-4, "板内差速可产生减薄，相同平均转角的刚体搬运不产生虚假壳厚变化");
	}

	internal static void ShorteningConvergesWithGridRefinement()
	{
		var driving = Driving().Select(turn => new PlateRotation(turn.PlateId, turn.Axis, turn.AngleRadians / 40)).ToArray();
		var spec = new EvolutionSpec();
		(double AreaKm2, double PeakKm, double WeightedKm) Measure(int resolution)
		{
			var ball = new Ball(resolution, 2);
			var state = State(ball);
			var initial = state.Surface.ContinentalCrust;
			var result = Transport(ball, state, new PlateMovementModule(driving, ball, spec));
			var columns = result.Surface.ContinentalCrust;
			double peak = 0, volume = 0, moment = 0;
			for (int cell = 0; cell < columns.Count; cell++)
			{
				double area = initial[cell].AreaKm2;
				double root = columns[cell].ExcessThicknessKm(spec.InitialContinentalThicknessKm, area);
				peak = Math.Max(peak, root);
				volume += root * area;
				moment += root * root * area;
			}
			Program.True(volume > 0, "汇聚侧存在增厚");
			return (volume / spec.InitialContinentalThicknessKm, peak, moment / volume);
		}

		var results = new[] { Measure(2), Measure(3), Measure(4) };
		// 同一驱动和初始半球。单格极值比体积加权厚度更受边界方向和格距影响。
		Program.True(results.Max(r => r.AreaKm2) < 1.05 * results.Min(r => r.AreaKm2), "总缩短面积不随细化漂移");
		Program.True(results.Max(r => r.PeakKm) < 1.65 * results.Min(r => r.PeakKm), "峰值不能随格距缩小成倍放大");
		Program.True(results.Max(r => r.WeightedKm) < 1.3 * results.Min(r => r.WeightedKm), "山根体积加权厚度接近");
	}

	internal static void ShorteningSharesOnlyNewRoots()
	{
		var ball = new Ball(3, 2);
		var columns = State(ball).Surface.ContinentalCrust.ToArray();
		var areas = columns.Select(c => c.AreaKm2).ToArray();
		int center = 0, shelf = ball.CellNeighbors[center][0], thin = ball.CellNeighbors[center][1];
		columns[shelf] = new ContinentalCrustColumn(.5 * areas[shelf], 17.5 * areas[shelf], 0);
		columns[thin] = new ContinentalCrustColumn(areas[thin], 28 * areas[thin], 0);
		// 旧山根 8 km，本轮有相当于 1 km 正常陆壳的重叠。只有最后 1 km 可分摊。
		columns[center] = new ContinentalCrustColumn(areas[center] * (1 + 1d / 35), 44 * areas[center], 1, 7, 3);
		var before = columns.ToArray();
		ContinentalShortening.Distribute(ball, columns, areas, 35, default);
		double retained = columns[center].VolumeKm3 / areas[center];
		Program.True(retained >= 43 && retained < 44, "保留旧山根，本轮挤压由邻格共同承担");
		Program.True(columns[shelf] == before[shelf] && columns[thin] == before[thin], "不穿过缺口或向减薄区分配挤压量");
		Program.Near(columns.Sum(c => c.VolumeKm3) / before.Sum(c => c.VolumeKm3), 1, 1e-12, "缩短分摊守恒基岩");
		Program.True(columns.Zip(before).All(pair => (pair.First with { VolumeKm3 = pair.Second.VolumeKm3 }) == pair.Second),
			"保留足迹、物源和表层记录");

		columns[center] = columns[center] with { AreaKm2 = areas[center] };
		var stationary = columns.ToArray();
		ContinentalShortening.Distribute(ball, columns, areas, 35, default);
		Program.True(columns.SequenceEqual(stationary), "没有新重叠时不再次分摊");
	}

	internal static void ClosingSurvivesGridRefinement()
	{
		double RemainingFraction(int resolution)
		{
			var ball = new Ball(resolution, 2);
			var state = State(ball);
			var driving = Driving();
			var motion = new PlateMotionSolver(ball, new EvolutionSpec()).Solve(state, driving, default);
			return Closing(ball, state, motion, driving) / Closing(ball, state, null, driving);
		}
		double coarse = RemainingFraction(2), fine = RemainingFraction(3);
		Console.WriteLine($"  陆陆剩余汇聚比例 res2 {coarse:P2} / res3 {fine:P2}");
		Program.True(fine > .7 * coarse && fine < 1.3 * coarse && fine < .5,
			"同一对大陆细化后保留同量级缩短，仍受接触阻力约束");
	}

	internal static void ReconstructionTracksOwnership()
	{
		var ball = new Ball(3, 2);
		var solver = new PlateMotionSolver(ball, new EvolutionSpec());
		var original = State(ball);
		var changed = State(ball, 43, p => p.Z > .1 ? 1 : 0);
		foreach (var state in new[] { original, State(ball, 40), changed, original })
		{
			var actual = solver.Solve(state, Driving(), default);
			var fresh = new PlateMotionSolver(ball, new EvolutionSpec()).Solve(state, Driving(), default);
			Program.True(actual.NodeOfCell.SequenceEqual(fresh.NodeOfCell)
				&& actual.NodeTurns.SequenceEqual(fresh.NodeTurns), "缓存只保存分区和权重，不沿用旧运动");
		}
	}

	internal static void InteriorMotionPreservesContactsAndMean()
	{
		var ball = new Ball(3, 2);
		var mesh = new PlateMechanicalMesh(ball);
		var owners = State(ball).Surface.PlateOfCell;
		var partition = new PlateMechanicalPartition(mesh, owners, default);
		var turns = partition.Centers.Select((center, node) => partition.Plates[node] == 0
			? Vector3.Up * (.02f * center.Z) : Vector3.Right * .03f).ToArray();
		var field = new PlateMotionReconstruction(mesh, owners, default).Resolve(turns, 2, default);
		Vector3 Original(int i) => turns[partition.NodeOfCell[i]];
		Vector3 Actual(int i) => field.NodeTurns[field.NodeOfCell[i]];
		double before = 0, after = 0, drift = 0;
		for (int i = 0; i < owners.Count; i++)
		{
			if (partition.Boundary[i] || owners[i] == 1)
				Program.True(Actual(i) == Original(i), "保持接触运动，转角不跨板界传播");
			drift += (Actual(i).Y - Original(i).Y) * mesh.Area[i];
		}
		foreach (var edge in mesh.Edges)
		{
			int a = edge.First, b = edge.Second;
			if (partition.Boundary[a] || partition.Boundary[b]) continue;
			before += Original(a).DistanceSquaredTo(Original(b));
			after += Actual(a).DistanceSquaredTo(Actual(b));
		}
		Program.True(after > 0 && after < .7 * before, "分散粗节点跳变并保留板内速度梯度");
		Program.Near(drift, 0, 1e-9, "保留面积加权的整板运动");
	}

	internal static void InteriorCrustContributesToPressure()
	{
		var ball = new Ball(3, 2);
		var mesh = new PlateMechanicalMesh(ball);
		var old = State(ball).Surface;
		var partition = new PlateMechanicalPartition(mesh, old.PlateOfCell, default);
		var columns = old.ContinentalCrust.ToArray();
		int center = Enumerable.Range(0, columns.Length).First(i =>
			ball.CellNeighbors[i].All(j => partition.NodeOfCell[j] == partition.NodeOfCell[i]));
		columns[center] = columns[center] with { VolumeKm3 = columns[center].VolumeKm3 * 1.5 };
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, old.PlateOfCell, old.HeightM, old.CrustTypes,
			old.CrustProvinceIds, old.CrustProvinces, old.SampledPlateOrientations, 0, old.BaseHeightM.ToArray(), columns);
		var loads = PlateGravitationalLoading.Build(mesh, partition, surface, new EvolutionSpec());
		Program.True(loads.Any(v => Math.Abs(v) > 1e-9), "未接触节点边缘的山根也能驱动展宽");
	}

	internal static void NextRoundInheritsResolvedTurns()
	{
		var ball = new Ball(2, 2);
		var state = State(ball);
		var spec = new EvolutionSpec();
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(new[] {
			new PlateMovementModule(Driving(), ball, spec) }, new PlateMovementRoundComposer());
		var first = pipeline.Prepare(state, 1);
		var actual = first.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId).Rotations.ToArray();
		Program.True(actual[0].AngleRadians < Driving()[0].AngleRadians
			&& state.Plates.All(plate => plate.RotationOverride == null), "碰撞减速仅写入候选状态");
		var expected = new PlateMotionSolver(ball, spec).Solve(first.Candidate, actual, default);
		var second = pipeline.Prepare(first.Candidate, 2).Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		Program.True(expected.NodeTurns.SequenceEqual(second.Deformation.NodeTurns),
			"第二轮从上一轮平均运动重新求解局部形变");
	}

	internal static void SustainedDrivingSurvivesContact()
	{
		// 全陆壳、仅推进运动模块。接触几何和物性相同，无洋底牵引改变驱动。
		var ball = new Ball(2, 2);
		var state = State(ball);
		var plan = Driving();
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(new[] {
			new PlateMovementModule(plan, ball, new EvolutionSpec(), state.Surface) }, new PlateMovementRoundComposer());
		double first = 0;
		for (int round = 1; round <= 5; round++)
		{
			var prepared = pipeline.Prepare(state, round);
			var result = prepared.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
			double closing = Closing(ball, state, result.Deformation, plan);
			if (round == 1) first = closing;
			Program.Near(closing, first, 1e-9, "相同外力、几何和材料下，接触后的缩短不自行衰减");
			Program.True(closing > 0 && closing < .5 * Closing(ball, state, null, plan), "实际运动仍受碰撞阻力约束");
			state = prepared.Candidate;
		}
		var plate = state.Plates[0];
		var fragment = plate.WithFragmentMotion(plate.ReferenceSeed, plate.RotationOverride);
		Program.True(plate.DrivingRotation != null && fragment.DrivingRotation == null
			&& plate.Extinguish().DrivingRotation == null, "分合后不再继承旧板块的独立驱动");
	}

	static WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput> ContinentalPipeline(
		Ball ball, WorldSpec spec, PlateMovementModule movement, bool accumulate)
		=> new(new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
			movement, new SculptingSurfaceTransportModule(ball, 3000, spec.Evolution, accumulate),
			new PlateMechanicsModule(ball, spec.Evolution), new PlateTopologyModule(ball),
			new SculptingTerrainModule(ball, spec.Terrain, new PlateLoadFlexure(ball, spec.Evolution), spec.Evolution)
		}, new PlateRoundTestSteps.TerrainComposer(ball));

	internal static void CollisionBudgetSeparatesInteriorShortening()
	{
		var ball = new Ball(2, 2);
		var state = State(ball);
		var spec = new WorldSpec();
		var audit = new OrogenyAudit(ball, spec, Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2));
		var plan = Driving().Select(r => new PlateRotation(r.PlateId, r.Axis, r.AngleRadians / 40)).ToArray();
		OrogenyAudit.Budget FirstStep(PlateMovementModule movement)
			=> audit.Measure(ContinentalPipeline(ball, spec, movement, false).Prepare(state, 1));
		var rigid = FirstStep(new PlateMovementModule(plan));
		var resisted = FirstStep(new PlateMovementModule(plan, ball, spec.Evolution, state.Surface));
		double direct = rigid.Shortening.DirectCollision.CrossPlateOverlapKm2;
		Program.True(direct > 0, "相向运动的全陆壳发生跨板重叠");
		Program.Near(rigid.Shortening.AllOverlapKm2 / direct, 1, 1e-6, "刚体板内无缩短");
		Program.Near(rigid.Shortening.NewRootKm3 / direct, 35, 1e-4, "正常厚度下全部重叠进入新增山根");
		Program.Near(rigid.Final.RootKm3 / rigid.Shortening.NewRootKm3, 1, 1e-5, "无侵蚀的首轮增厚库存闭合");
		var collision = resisted.Shortening.DirectCollision;
		Program.True(collision.CrossPlateOverlapKm2 > 0 && collision.CrossPlateOverlapKm2 < direct
			&& collision.SinglePlateOverlapKm2 > 0, "接触使直接重叠减少且板内仍有缩短");
		Program.Near((collision.CrossPlateOverlapKm2 + collision.SinglePlateOverlapKm2)
			/ resisted.Shortening.AllOverlapKm2, 1, 1e-6, "全陆壳的跨板与板内重叠无重复");
		Console.WriteLine($"  刚体重叠 {direct:F1} km²，受阻后跨板 {collision.CrossPlateOverlapKm2:F1}、板内 {collision.SinglePlateOverlapKm2:F1} km²");
	}

	internal static void UniformRootSupportsHighMountains()
	{
		var ball = new Ball(2, 2);
		var state = State(ball, 46);
		var spec = new WorldSpec();
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var audit = new OrogenyAudit(ball, spec, areas);
		var stopped = new PlateMovementModule(Driving().Select(r => new PlateRotation(r.PlateId, r.Axis, 0)));
		var pipeline = ContinentalPipeline(ball, spec, stopped, false);
		for (int round = 1; round <= 2; round++)
		{
			var step = pipeline.Prepare(state, round);
			var budget = audit.Measure(step);
			Program.True(budget.Shortening == null, "无本轮缩短");
			Program.Near(budget.Final.RootKm3 / areas.Sum(), 11, 1e-8, "旧山根仍完整");
			Program.Near(budget.Elevation.Highest.FlexureM, 0, .01, "均匀载荷无额外挠曲修正");
			Program.Near(budget.Elevation.Highest.HeightM, 240 + 11000 * (1 - 2800d / 3300), .01, "按密度差支撑地表");
			Program.Near(budget.Elevation.MountainKm2 / areas.Sum(), 1, 1e-9, "全部越过高山线");
			state = step.Candidate;
		}
	}

	internal static void SustainedConvergenceBuildsRoots()
	{
		var ball = new Ball(2, 2);
		var state = State(ball);
		var spec = new WorldSpec();
		var plan = Driving().Select(r => new PlateRotation(r.PlateId, r.Axis, r.AngleRadians / 40)).ToArray();
		var pipeline = ContinentalPipeline(ball, spec, new PlateMovementModule(plan, ball, spec.Evolution, state.Surface), true);
		var initial = state.Surface.ContinentalCrust;
		double volume = initial.Sum(c => c.VolumeKm3);
		double early = 0;
		for (int round = 1; round <= 20; round++)
		{
			state = pipeline.Prepare(state, round).Candidate;
			if (round == 5) early = state.Surface.HeightM.Max() - 240;
		}
		var surface = state.Surface;
		int peak = Enumerable.Range(0, surface.CellCount).MaxBy(i => surface.HeightM[i]);
		double rise = surface.HeightM[peak] - 240;
		Console.WriteLine($"  平坦大陆最大隆起，第 5 轮 {early:F1} m，第 20 轮 {rise:F1} m");
		Program.True(early > 0 && rise > 2 * early && surface.HeightM.Min() < 240, "碰撞持续造山，张开侧沉降");
		Program.True(surface.ContinentalCrust[peak].VolumeKm3 > initial[peak].VolumeKm3
			&& Math.Abs(surface.BaseHeightM[peak] - 240) < .01, "山峰由增厚的地壳支撑，基底保持平坦");
		Program.Near(surface.ContinentalCrust.Sum(c => c.VolumeKm3) / volume, 1, 1e-10, "隆起不增加总岩量");
	}

	internal static void MaterialStrengthChangesDistributedDeformation()
	{
		var ball = new Ball(2, 2); var weak = State(ball, 17.5); var strong = State(ball, 70);
		var solver = new PlateMotionSolver(ball, new EvolutionSpec()); var driving = Driving();
		var weakMotion = solver.Solve(weak, driving, default); var strongMotion = solver.Solve(strong, driving, default);
		double weakClosing = Closing(ball, weak, weakMotion, driving), strongClosing = Closing(ball, strong, strongMotion, driving);
		Console.WriteLine($"  薄/厚陆壳的剩余汇聚 {weakClosing:F5} / {strongClosing:F5}");
		Program.True(strongClosing < weakClosing, "较强大陆的接触阻力更大，汇聚分配随材料状态改变");
	}

	internal static void RootWeakeningIsConfinedToThickCrust()
	{
		var ball = new Ball(1, 2);
		var old = State(ball).Surface;
		var mesh = new PlateMechanicalMesh(ball);
		var partition = new PlateMechanicalPartition(mesh, old.PlateOfCell, default);
		var spec = new EvolutionSpec();
		double Mobility(double relativeThickness)
		{
			var columns = old.ContinentalCrust.Select((column, cell) => ball.CellDirs[cell].Z > .5
				? column with { VolumeKm3 = column.VolumeKm3 * relativeThickness } : column).ToArray();
			var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, old.PlateOfCell, old.HeightM, old.CrustTypes,
				old.CrustProvinceIds, old.CrustProvinces, old.SampledPlateOrientations, 0, old.BaseHeightM.ToArray(), columns);
			double[] loads = PlateGravitationalLoading.Build(mesh, partition, surface, spec);
			return Math.Sqrt(loads.Sum(v => v * v)) / Math.Abs(relativeThickness * relativeThickness - 1);
		}
		double reference = Mobility(.9);
		Program.Near(Mobility(.7) / reference, 1, 1e-6, "减薄地区的单位压力响应保持稳定");
		Program.True(Mobility(1.5) > Mobility(1.2) && Mobility(1.2) > reference, "增厚山根逐步弱化");
		Program.Near(Mobility(1.7) / Mobility(1.5), 1, 1e-6, "山根弱化有上限");
		// 42 km 陆壳的弱化份额为 40%，共同应变时阻力比例为 0.6 + 0.4 × 0.1。
		Program.Near(Mobility(1.2) / reference, 1 / .64, 1e-6, "年轻山根仍由未弱化部分承担阻力");
		double fullStep = Mobility(1.2);
		spec.StepYears /= 2;
		Program.Near(Mobility(1.2) / fullStep, .5, 1e-6, "同一壳厚场的重力载荷与轮次时长成正比");
	}

	internal static void LowerCrustMobilityRisesAsRootsThicken()
	{
		var ball = new Ball(1, 2);
		var initial = State(ball);
		var spec = new EvolutionSpec { StepYears = 1000 };
		var dynamics = new ContinentalCrustDynamics(ball, spec);
		var stopped = Driving().Select(t => new PlateRotation(t.PlateId, t.Axis, 0)).ToArray();

		// 短步长下单次通量正比于厚度差和通道厚度的三次方，除去这两项后只比较流动性。
		double Mobility(double excessKm)
		{
			var columns = initial.Surface.ContinentalCrust.ToArray();
			double rootVolume = columns[0].AreaKm2 * excessKm;
			columns[0] = columns[0] with { VolumeKm3 = columns[0].VolumeKm3 + rootVolume };
			var surface = initial.Surface.WithRedistributedRock(initial.Surface.HeightM.ToArray(), columns);
			var state = new WorldSculptingState(initial.WorldId, ball.Res, ball.Radius, initial.Plates, surface);
			var stationary = new PlateMovementResult(state, new WorldSculptingRound(1), state.Plates, stopped);
			var result = dynamics.Advance(stationary, null, new SculptingCrustContact[columns.Length], default).Material;
			Program.Near(result.Sum(c => c.VolumeKm3) / columns.Sum(c => c.VolumeKm3), 1, 1e-12, "山根展宽守恒");
			double exported = columns[0].VolumeKm3 - result[0].VolumeKm3;
			return exported / rootVolume / Math.Pow(.5 * spec.InitialContinentalThicknessKm + excessKm, 3);
		}

		double young = Mobility(1), growing = Mobility(9), mature = Mobility(17.5);
		Program.True(young > 0 && young < growing && growing < mature, "薄山根逐渐弱化，展宽加快");
		Program.Near(Mobility(22) / mature, 1, 1e-7, "厚山根的流动性有上限");
	}

	internal static void ThickenedCrustSpreadsAfterDrivingStops()
	{
		var ball = new Ball(2, 2); var initial = State(ball); var old = initial.Surface;
		var columns = old.ContinentalCrust.Select((column, cell) => column with
			{ VolumeKm3 = column.AreaKm2 * (35 + 20 * Math.Max(0, ball.CellDirs[cell].Z)) }).ToArray();
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, old.PlateOfCell, old.HeightM, old.CrustTypes,
			old.CrustProvinceIds, old.CrustProvinces, old.SampledPlateOrientations, 0, old.BaseHeightM.ToArray(), columns);
		var state = new WorldSculptingState(initial.WorldId, ball.Res, ball.Radius, initial.Plates, surface);
		var stopped = new[] { new PlateRotation(0, new SpherePointD(0, 1, 0), 0), new PlateRotation(1, new SpherePointD(0, 1, 0), 0) };
		var motion = new PlateMotionSolver(ball, new EvolutionSpec()).Solve(state, stopped, default);
		Program.True(motion != null && motion.HasLocalDeformation, "无外部驱动时增厚区域仍产生重力展宽响应");
		double outward = 0;
		for (int cell = 0; cell < ball.CellIds.Length; cell++)
		{
			var point = ball.CellDirs[cell];
			if (point.Z is < .2f or > .8f) continue;
			outward += motion.NodeTurns[motion.NodeOfCell[cell]].Cross(point).Z;
		}
		Program.True(outward < -1e-5, "材料从厚壳高势能区域向较薄区域运动");
	}

	internal static void AddingCommonRotationPreservesContactResponse()
	{
		var ball = new Ball(2, 2); var initial = State(ball);
		var common = new Vector3(0, .03f, .02f);
		var shifted = Driving().Select(rotation => PlateKinematics.Rotation(rotation.PlateId,
			PlateKinematics.TurnVector(rotation) + common)).ToArray();
		var solver = new PlateMotionSolver(ball, new EvolutionSpec());
		var baseline = solver.Solve(initial, Driving(), default); var translated = solver.Solve(initial, shifted, default);
		for (int node = 0; node < baseline.NodeTurns.Count; node++)
			Program.True((translated.NodeTurns[node] - baseline.NodeTurns[node] - common).Length() < 1e-6,
				"叠加共同旋转不改变接触形变分配");
	}

	internal static void ForwardFootprintsAndBackwardSamplingAgree()
	{
		var ball = new Ball(2, 2); var initial = State(ball);
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(new[] {
			new PlateMovementModule(Driving(), ball, new EvolutionSpec()) }, new PlateMovementRoundComposer());
		var prepared = pipeline.Prepare(initial, 1, default);
		var movement = prepared.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		var sampler = new SculptingMotionSampler(ball, movement);
		double largest = 0;
		for (int cell = 0; cell < ball.CellIds.Length; cell++)
		{
			var back = sampler.Backtrack(initial.Surface.PlateOfCell[cell], sampler.ProjectSource(cell));
			largest = Math.Max(largest, back.DistanceTo(ball.CellDirs[cell]));
		}
		Console.WriteLine($"  实际运动正反向采样最大往返误差 {largest * 6371:F3} km");
		Program.True(largest * 6371 < .02 * SpatialScale.Of(ball).NeighborCenterKm,
			"材料正向足迹和地表反向采样保持同一运动，误差小于格距的百分之二");
	}

	internal static void ResolvedMotionTransportsMaterialAndRetainsDeformedElevations()
	{
		var ball = new Ball(1, 2); var state = State(ball); var spec = new EvolutionSpec();
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(new
			IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[] {
				new PlateMovementModule(Driving(), ball, spec), new SculptingSurfaceTransportModule(ball, 3000, spec),
				new PlateMechanicsModule(ball, spec), new PlateTopologyModule(ball), new SculptingTerrainModule(ball, new TerrainSpec())
			}, new PlateRoundTestSteps.TerrainComposer(ball));
		double volume = state.Surface.ContinentalCrust.Sum(column => column.VolumeKm3);
		for (int round = 1; round <= 4; round++)
		{
			var prepared = pipeline.Prepare(state, round, default);
			var motion = prepared.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
			var transport = prepared.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			if (round == 1) Program.True(motion.Deformation != null && transport.RequiresElevationRebase,
				"运动场进入生产搬运，并要求保留内部形变后的参考地表");
			state = prepared.Candidate;
			Program.Near(state.Surface.ContinentalCrust.Sum(column => column.VolumeKm3) / volume, 1, 1e-10, "分布式形变搬运保持陆壳体积");
			Program.True(state.Surface.HeightM.All(float.IsFinite), "分布式搬运地形有限");
			if (transport.RequiresElevationRebase)
				for (int cell = 0; cell < state.Surface.CellCount; cell++)
				{
					Program.True(state.PlateElevations.TryGet(state.Surface.PlateOfCell[cell], cell, state.Surface.CrustTypes[cell], out float height),
						"变形后的参考地表覆盖所有实际材料格");
					Program.Near(height, state.Surface.BaseHeightM[cell], 1e-5, "变形保留在下一轮基底中");
				}
		}
	}

	static PlateRotation[] Driving() => new[] { new PlateRotation(0, new SpherePointD(0, 1, 0), .04),
		new PlateRotation(1, new SpherePointD(0, 1, 0), -.04) };

	static WorldSculptingState State(Ball ball, double thicknessKm = 35, Func<Vector3, int> owner = null)
	{
		int n = ball.CellIds.Length; var axis = new SpherePointD(0, 1, 0);
		var plates = new[] { new SculptingPlateState(0, 3, axis, RotationD.Identity), new SculptingPlateState(1, 3, axis, RotationD.Identity) };
		int[] owners = ball.CellDirs.Select(owner ?? (point => point.X >= 0 ? 0 : 1)).ToArray();
		var crust = ball.CellIds.Select(id => { double area = SpatialScale.ExactCellAreaKm2(id); return new ContinentalCrustColumn(area, area * thicknessKm, 0); }).ToArray();
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners, Enumerable.Repeat(240f, n),
			Enumerable.Repeat(CrustType.Continental, n), new int[n], new[] { new CrustProvince(0, CrustType.Continental, 0, owners[0], n) },
			plates.Select(plate => plate.Orientation), 0, Enumerable.Repeat(240f, n).ToArray(), crust);
		return new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, plates, surface);
	}

	static double Closing(Ball ball, WorldSculptingState state, PlateDeformationMotion motion, PlateRotation[] driving)
	{
		double sum = 0, weight = 0;
		foreach (var edge in new PlateMechanicalMesh(ball).Edges)
		{
			int a = state.Surface.PlateOfCell[edge.First], b = state.Surface.PlateOfCell[edge.Second];
			if (a == b) continue;
			var point = (ball.CellDirs[edge.First] + ball.CellDirs[edge.Second]).Normalized();
			var normal = (ball.CellDirs[edge.Second] - ball.CellDirs[edge.First]).Normalized();
			double baseline = (PlateKinematics.TurnVector(driving[a]) - PlateKinematics.TurnVector(driving[b])).Cross(point).Dot(normal);
			if (baseline <= 1e-8) continue;
			var first = motion == null ? PlateKinematics.TurnVector(driving[a]) : motion.NodeTurns[motion.NodeOfCell[edge.First]];
			var second = motion == null ? PlateKinematics.TurnVector(driving[b]) : motion.NodeTurns[motion.NodeOfCell[edge.Second]];
			sum += (first - second).Cross(point).Dot(normal) * edge.Length; weight += edge.Length;
		}
		return sum / weight;
	}
}
