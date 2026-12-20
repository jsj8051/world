using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal sealed class EarthlikeSuite : ITestSuite
{
	public string Name => "earthlike";
	public int Order => 22;
	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("山带跟踪要求三轮同源、跨度和基岩支撑", MountainContinuity),
		new TestCase("固定位置与随板块移动的陆地重合率分开计量", TracedLand),
		new TestCase("大陆挤压局部化不把区域厚壳当作缝合带", LocalizedCompression),
		new TestCase("初始陆架随动，深洋及新生海床保留完整冷却", CoolingFollowsBasement),
		new TestCase("共同旋转与零位移不反复抹平随动基底", AdvectedBasement),
		new TestCase("河口泥沙只分给可达海格，封闭时原地沉积", EstuaryPreservesSediment),
		new TestCase("基底永久编辑中断回溯，保留同板其他地形", EditedBasementEndsTrace),
		new TestCase("陆壳长波偏移受限且保留独立地形细节", ContinentalNoiseBias),
		new TestCase("面积分位数按实际权重处理端点和空集合", QuantileWeights),
	};

	static void TracedLand()
	{
		var ball = new Ball(2, 2);
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var first = ball.CellDirs[0];
		var axis = first.Cross(Vector3.Up).Normalized();
		double length = Math.Sqrt((double)axis.X * axis.X + (double)axis.Z * axis.Z);
		var pole = new SpherePointD(axis.X / length, 0, axis.Z / length);
		const double turn = .25;
		int target = BallGeoIndex.CellAt(ball, first.Rotated(axis, (float)turn));
		var heights = new float[areas.Length];
		heights[0] = 11;
		var start = World(ball, RotationD.Identity, heights, _ => 35);
		var tracer = new SurfaceContinuity(ball, start.Surface, areas);
		var still = tracer.Measure(start.Surface);
		Program.True(still.OriginalCoastStillCoastFraction == 1 && still.LandIntersectionOverUnion == 1
			&& still.TracedLandStillDryFraction == 1, "未移动时海岸和陆地重叠");
		var pose = RotationOps.FromAxisAngle(pole, turn);
		var moved = start.Plates[0].WithOrientation(pose);
		tracer.Advance(new PlateMovementResult(start, new WorldSculptingRound(1), new[] { moved },
			new[] { new PlateRotation(0, pole, turn) }));
		var next = new float[areas.Length];
		next[target] = 11;
		var shifted = tracer.Measure(World(ball, pose, next, _ => 35).Surface);
		Program.True(shifted.LandIntersectionOverUnion == 0 && shifted.OriginalLandStillDryFraction == 0
			&& shifted.TracedLandStillDryFraction == 1, "移动后原地淹没，原材料落在新陆地");
		Program.Near(shifted.MeanNetDisplacementKm, turn * SphericalFbmNoise.WorldRadiusKm, .01, "随动点位移");
		Program.True(shifted.DrownedKm2 == areas[0] && shifted.EmergedKm2 == areas[target], "进退使用格面积");
	}

	static void QuantileWeights()
	{
		var samples = new List<(double, double)> { (12, 1), (5, 5), (1, 1), (0, 0), (20, 0) };
		Program.True(WeightedQuantile.InPlace(samples, 0) == 1 && WeightedQuantile.InPlace(samples, 1) == 12
			&& WeightedQuantile.InPlace(samples, .5) == 5, "忽略无面积样本");
		Program.True(WeightedQuantile.InPlace(new(), .5) == null, "空样本无中位数");
		Program.Throws(() => WeightedQuantile.InPlace(new() { (2, -1) }, .5), "拒绝负权重");
	}

	static void ContinentalNoiseBias()
	{
		var ball = new Ball(0, 2);
		var spec = new TerrainSpec { LandBaseM = 10, LargeVariationM = 40 };
		int n = ball.CellIds.Length;
		var continental = Enumerable.Repeat(true, n).ToArray();
		continental[0] = false;
		foreach (float noise in new[] { .1f, -.5f, .5f })
		{
			var large = Enumerable.Repeat(noise, n).ToArray();
			large[1] = 0;
			var height = large.Select((v, i) => v * spec.LargeVariationM + i).ToArray();
			float first = height[0];
			ContinentalReliefAmplitude.Limit(ball, spec, continental, new LandFieldOps.Field(height, large));
			Program.True(height[0] == first && height[1] == 1, "洋底和原有长波零点不变");
			for (int i = 2; i < n; i++)
				Program.Near(height[i] - i, Math.Clamp(noise * 40, -10, 10), .0001, "只收敛过强的大陆偏移");
		}
	}

	static void EstuaryPreservesSediment()
	{
		var ball = new Ball(2, 2);
		var area = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var marine = new EstuaryDeposition(ball, area);
		int shallow = ball.CellNeighbors[0][0], deep = ball.CellNeighbors[0][1];
		float[] heights = Enumerable.Repeat(11f, area.Length).ToArray();
		heights[0] = 10;
		heights[shallow] = 0;
		heights[deep] = -5000;
		var sediment = new double[area.Length];
		marine.Distribute(0, 123, heights, 10, (i, volume) => sediment[i] += volume);
		Program.Near(sediment.Sum(), 123, 1e-12, "入海泥沙守恒");
		Program.True(sediment.Count(v => v > 0) == 3 && sediment[deep] > sediment[shallow]
			&& sediment[shallow] > 0 && sediment[0] > 0, "只沉积到河口和相连的海床");
		heights[deep] = heights[shallow] = 11;
		Array.Clear(sediment);
		marine.Distribute(0, 123, heights, 10, (i, volume) => sediment[i] += volume);
		Program.True(sediment[0] == 123 && sediment.Sum() == 123, "不跨越陆地搬运");
	}

	static void EditedBasementEndsTrace()
	{
		var ball = new Ball(1, 2);
		int n = ball.CellIds.Length;
		var columns = new SculptingSurfaceGaps.Columns(n);
		var world = World(ball, RotationD.Identity, columns.Heights, _ => 35);
		var advection = new BasementAdvection(ball, world, 1, default);
		for (int i = 0; i < n; i++)
			advection.TrySample(i, 0, CrustType.Continental, ball.CellDirs[i], out columns.Heights[i]);
		var missing = new bool[n];
		missing[1] = true;
		var prior = advection.Finish(1, columns, missing);
		columns.Heights[0] = 300;
		columns.Owners[2] = 1;
		var next = World(ball, RotationD.Identity, columns.Heights, _ => 35, prior);
		advection = new BasementAdvection(ball, next, 2, default);
		bool Traced(int cell) => advection.TrySample(cell, 0, CrustType.Continental, ball.CellDirs[cell], out _);
		Program.True(!Traced(0) && !Traced(1) && Traced(2), "旧缓存冻结，永久编辑与来源缺失改走本地采样");
	}

	static void MountainContinuity()
	{
		var ball = new Ball(2, 2);
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var spec = new EvolutionSpec();
		var center = ball.CellDirs[0];
		var axis = center.Cross(Vector3.Up).Normalized();
		double length = Math.Sqrt((double)axis.X * axis.X + (double)axis.Z * axis.Z);
		var pole = new SpherePointD(axis.X / length, 0, axis.Z / length);
		const double step = .18;
		Vector3 At(int index) => center.Rotated(axis, (float)(index * step));
		bool Tracks(int[] positions, bool rooted = true, bool isolated = false, bool move = false)
		{
			var tracker = new MountainBeltTracker(ball, areas, spec);
			var previous = Frame(0);
			for (int n = 1; n <= positions.Length; n++)
			{
				var next = Frame(positions[n - 1]);
				var moved = previous.Plates[0].WithOrientation(next.Plates[0].Orientation);
				var movement = new PlateMovementResult(previous, new WorldSculptingRound(97 + n), new[] { moved },
					new[] { new PlateRotation(0, pole, move ? step : 0) });
				tracker.Measure(next.Surface, movement);
				previous = next;
			}
			return tracker.Persistent;

			WorldSculptingState Frame(int index)
			{
				var pose = RotationOps.FromAxisAngle(pole, move ? index * step : 0);
				var height = ball.CellDirs.Select(p => p.DistanceTo(At(index)) < (isolated ? .01 : .084) ? 1810f : 10f).ToArray();
				return World(ball, pose, height, i => rooted && height[i] > 10 ? 47 : 35);
			}
		}
		Program.True(Tracks(new[] {0, 0, 0}) && Tracks(new[] {1, 2, 3}, move: true), "保留静止或移动的山带");
		Program.True(!Tracks(new[] {0, 1, 0}) && !Tracks(new[] {0, 0}), "中断和短期山带均不合格");
		Program.True(!Tracks(new[] {0, 0, 0}, rooted: false) && !Tracks(new[] {0, 0, 0}, isolated: true),
			"临时抬升和孤峰不能充当山带");
	}

	static void LocalizedCompression()
	{
		var ball = new Ball(1, 2);
		int other = ball.CellNeighbors[0][0];
		double Resistance(Func<int, double> thickness)
		{
			var world = World(ball, RotationD.Identity, new float[ball.CellIds.Length], thickness);
			return ContinentalCompression.ContactResistance(ball, world.Surface, 0, other, 35);
		}
		Program.Near(Resistance(_ => 45), 1, 1e-10, "区域增厚不解除接触阻力");
		double resistance = Resistance(i => i == 0 ? 45 : 35);
		Program.True(resistance is > 0 and < 1, "局部山根减小后续汇聚阻力，仍有残余强度");
		double shortStep = ContinentalCompression.ConfinementKmPerStrain(1e12, 4000);
		Program.Near(shortStep, 2 * ContinentalCompression.ConfinementKmPerStrain(2e12, 4000), 1e-10,
			"相同缩短速率的围压不随时间步变化");
	}

	static void CoolingFollowsBasement()
	{
		var ball = new Ball(0, 2);
		var spec = new EvolutionSpec();
		var cooling = new OceanCooling(spec);
		var heights = Enumerable.Repeat(-4000f, ball.CellIds.Length).ToArray();
		heights[0] = -100;
		var world = World(ball, RotationD.Identity, heights, null);
		var samples = Enumerable.Range(0, heights.Length).ToArray();
		samples[2] = -1;
		var first = cooling.Advance(world, samples, world.Surface.CrustTypes, heights, default);
		Program.True(first.Columns[0].CoolingFraction is > 0 and < .1 && first.Columns[1].CoolingFraction == 1,
			"浅陆架的热沉降份额小于深洋");
		world = new WorldSculptingState(world.WorldId, ball.Res, ball.Radius, world.Plates, world.Surface, null,
			world.ModuleStates.With(first));
		samples[0] = 1;
		samples[1] = 0;
		samples[2] = 2;
		Array.Fill(heights, -500f);
		var second = cooling.Advance(world, samples, world.Surface.CrustTypes, heights, default);
		Program.True(second.Columns[1].CoolingFraction == first.Columns[0].CoolingFraction && heights[1] > heights[0],
			"海床位置互换后保留原有冷却份额");
		Program.Near(heights[2], -500 - spec.CoolingDepthMPerSqrtMa * Math.Sqrt(spec.StepYears / 1e6), .001,
			"新洋底不继承旧陆架冷却折减");
	}

	static void AdvectedBasement()
	{
		var ball = new Ball(2, 2);
		var initial = ball.CellDirs.Select(p => 300f * MathF.Sin(31 * p.X) * MathF.Cos(24 * p.Z)).ToArray();
		foreach (float step in new[] { 0, .003f })
		{
			var world = World(ball, RotationD.Identity, initial, _ => 35);
			var once = new SculptingElevationSampler(ball, PlateElevationState.FromSurface(world.Surface, default));
			double error = 0, repeatedError = 0;
			var repeated = world;
			for (int round = 1; round <= 20; round++)
			{
				var advection = new BasementAdvection(ball, world, round, default);
				var columns = new SculptingSurfaceGaps.Columns(initial.Length);
				var sampled = new float[initial.Length];
				var resample = new SculptingElevationSampler(ball, PlateElevationState.FromSurface(repeated.Surface, default));
				for (int i = 0; i < initial.Length; i++)
				{
					var point = ball.CellDirs[i].Rotated(Vector3.Up, -step);
					Program.True(advection.TrySample(i, 0, CrustType.Continental, point, out columns.Heights[i]), "同板来源连续");
					resample.TrySample(0, CrustType.Continental, point, -1, out sampled[i]);
					if (round != 20) continue;
					once.TrySample(0, CrustType.Continental, ball.CellDirs[i].Rotated(Vector3.Up, -step * round), -1, out float reference);
					error += Math.Abs(columns.Heights[i] - reference);
					repeatedError += Math.Abs(sampled[i] - reference);
				}
				var map = advection.Finish(round, columns, new bool[initial.Length]);
				world = World(ball, RotationD.Identity, columns.Heights, _ => 35, map);
				repeated = World(ball, RotationD.Identity, sampled, _ => 35);
			}
			Console.WriteLine($"  每步 {step} rad，随动/逐轮重采样平均误差 {error / initial.Length:F3}/{repeatedError / initial.Length:F3} m");
			Program.True(step == 0 ? error < .001 : error < .3 * repeatedError, "随动高程接近一次直接采样");
		}
	}

	static WorldSculptingState World(Ball ball, RotationD pose, float[] heights, Func<int, double> thickness,
		BasementReference reference = null)
	{
		int count = heights.Length;
		var plate = new SculptingPlateState(0, 3, new SpherePointD(1, 0, 0), pose);
		bool ocean = thickness == null;
		var material = new ContinentalCrustColumn[count];
		for (int i = 0; i < count && !ocean; i++)
		{
			double area = SpatialScale.ExactCellAreaKm2(ball.CellIds[i]);
			material[i] = new(area, area * thickness(i), 0);
		}
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, new int[count], heights,
			Enumerable.Repeat(ocean ? CrustType.Oceanic : CrustType.Continental, count),
			Enumerable.Repeat(ocean ? -1 : 0, count),
			ocean ? Array.Empty<CrustProvince>() : new[] { new CrustProvince(0, CrustType.Continental, 0, 0, count) },
			new[] { pose }, 10, (float[])heights.Clone(), material);
		return new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, new[] { plate }, surface,
			null, reference == null ? null : SculptingModuleStates.Empty.With(reference));
	}
}
