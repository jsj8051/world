using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class ContinentalCrustTests
{
	internal static void CollisionConservesRockAndRootsSpreadAfterMotionStops()
	{
		var ball = new Ball(2, 2);
		var axis = new SpherePointD(0, 1, 0);
		var plates = new[] { new SculptingPlateState(0, 3, new SpherePointD(1, 0, 0), RotationD.Identity),
			new SculptingPlateState(1, 3, new SpherePointD(-1, 0, 0), RotationD.Identity) };
		int[] owners = ball.CellDirs.Select(p => p.X > 0 ? 0 : 1).ToArray();
		var crust = ball.CellDirs.Select(p => p.Z < .1f ? CrustType.Continental : CrustType.Oceanic).ToArray();
		bool OnContinent(int cell) => crust[cell] == CrustType.Continental;
		var cells = Enumerable.Range(0, owners.Length).ToArray();
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners,
			cells.Select(i => OnContinent(i) ? 240f : -3000f), crust, cells.Select(i => OnContinent(i) ? 0 : -1),
			new[] { new CrustProvince(0, CrustType.Continental, cells.First(OnContinent),
				owners[cells.First(OnContinent)], cells.Count(OnContinent)) }, plates.Select(p => p.Orientation), 0);
		var state = new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, plates, surface);
		var transport = new SculptingSurfaceTransportModule(ball, 2000);
		var terrain = new SculptingTerrainModule(ball, new TerrainSpec());
		var collide = Pipeline(.035);
		var stop = Pipeline(0);
		double[] areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		double initialArea = cells.Where(OnContinent).Sum(i => areas[i]);
		var rock = new EvolutionSpec();
		double normalKm = rock.InitialContinentalThicknessKm;
		double buoyancy = 1000 * (1 - rock.ContinentalDensityKgM3 / rock.MantleDensityKgM3);
		double initialVolume = initialArea * normalKm;
		float[] atStop = null;
		const int lastCollision = 8;
		for (int round = 1; round <= 128; round++)
		{
			if (round == lastCollision + 1)
			{
				// This material test stops every fragment as well as the original plates.
				// Fragment motion overrides are prescribed inputs, so construct an explicitly stationary input state.
				var stopped = state.Plates.Select(plate =>
				{
					var stationary = new SculptingPlateState(plate.PlateId, plate.Density, plate.ReferenceSeed, plate.Orientation);
					return plate.IsExtinct ? stationary.Extinguish() : stationary;
				}).ToArray();
				state = new WorldSculptingState(state.WorldId, state.H3Resolution, state.Radius,
					stopped, state.Surface, state.PlateElevations, state.ModuleStates);
				stop = Pipeline(0, stopped.Length);
			}
			var pipeline = round <= lastCollision ? collide : stop;
			var result = pipeline.Prepare(state, round, CancellationToken.None);
			if (round > lastCollision)
				Program.True(result.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId).Rotations.All(rotation => rotation.AngleRadians == 0),
					"停撞阶段所有原板块和新碎片的输入运动均为零");
			state = result.Candidate;
			var material = state.Surface.ContinentalCrust;
			Program.Near(material.Sum(c => c.VolumeKm3) / initialVolume, 1, 1e-10, $"第 {round} 轮陆壳体积守恒");
			Program.True(cells.All(i => material[i].AreaKm2 >= 0 && material[i].AreaKm2 <= areas[i] * (1 + 1e-12)
				&& material[i].VolumeKm3 >= 0), "逐格陆壳面积有界，库存非负");
			var transportResult = result.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			var transported = transportResult.Surface;
			var roots = new float[cells.Length];
			foreach (int i in cells)
			{
				var age = transportResult.OceanThermal.Columns[i];
				double cooling = transported.CrustTypes[i] == CrustType.Oceanic
					? rock.CoolingDepthMPerSqrtMa * (Math.Sqrt(Math.Min(age.AgeMa, rock.MaxCoolingAgeMa))
						- Math.Sqrt(Math.Min(age.ReferenceAgeMa, rock.MaxCoolingAgeMa))) : 0;
				roots[i] = (float)(transported.HeightM[i] - transported.BaseHeightM[i] + cooling);
				double support = transportResult.Contacts[i] == SculptingCrustContact.OceanSpreading
					? 0 : buoyancy * (material[i].VolumeKm3 - normalKm * material[i].AreaKm2) / areas[i];
				Program.Near(roots[i], support, .01, $"第 {round} 轮第 {i} 格扣除洋底冷却后只含本轮壳厚支撑");
			}
			if (round == lastCollision)
			{
				atStop = roots;
				Program.True(atStop.Max() > 1000 && material.Sum(c => c.AreaKm2) < .99 * initialArea,
					"两块大陆汇聚时占地缩短，局部形成山根");
			}
			if (round == 128)
			{
				Console.WriteLine($"  停撞后山根支撑高度 {atStop.Max():F0} → {roots.Max():F0} m，新增 150 m 山麓 {cells.Count(i => atStop[i] < 20 && roots[i] > 150)} 格");
				Program.True(roots.Max() < atStop.Max() - 200
					&& cells.Any(i => atStop[i] < 20 && roots[i] > 150), "停撞后高峰下降，山带向低地展宽");
				Program.True(cells.Where(i => state.Surface.CrustTypes[i] == CrustType.Continental)
					.Count(i => roots[i] < 50) > .2 * cells.Count(OnContinent), "远离山带的大陆保留低地");
			}
		}

		WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput> Pipeline(double angle, int count = 2)
			=> new(new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[]
			{
				new PlateMovementModule(Enumerable.Range(0, count).Select(id => new PlateRotation(id, axis, id % 2 == 0 ? angle : -angle))),
				transport, new PlateMechanicsModule(ball, new EvolutionSpec()), new PlateTopologyModule(ball), terrain
			}, new PlateRoundTestSteps.TerrainComposer(ball));
	}

	internal static void OverloadedBeltRedistributesAcrossMultipleRings()
	{
		var ball = new Ball(2, 2);
		double[] areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var material = new ContinentalCrustColumn[areas.Length];
		int[] donors = Enumerable.Repeat(-1, areas.Length).ToArray();
		const double normalKm = 35, yieldKm = 25;
		for (int cell = 0; cell < areas.Length; cell++)
		{
			if (ball.CellDirs[cell].X < .91f) continue;
			material[cell] = new(areas[cell], areas[cell] * 180, 3);
			donors[cell] = cell;
		}
		double volume = material.Sum(c => c.VolumeKm3);
		double footprint = material.Sum(c => c.AreaKm2);
		ContinentalRootCollapse.Redistribute(ball, material, areas, donors, normalKm, yieldKm, default);
		Program.Near(material.Sum(c => c.VolumeKm3) / volume, 1, 1e-12, "过厚山根的超额体积全部进入周边地壳");
		Program.True(material.Sum(c => c.AreaKm2) > 1.5 * footprint
			&& material.Select((c, i) => (c.VolumeKm3 - normalKm * c.AreaKm2) / areas[i]).Max() <= yieldKm + 1e-7,
			"连续过厚带可向多个邻接圈展宽");
		for (int cell = 0; cell < areas.Length; cell++)
		{
			if (material[cell].VolumeKm3 == 0) continue;
			Program.True(material[cell].ProvinceId == 3 && donors[cell] >= 0 && ball.CellDirs[cell].X > 0,
				"展宽的物质保留来源且局限于碰撞区周边");
		}
	}

	internal static void LongRunPreservesContinentalLowlands()
	{
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var sim = new WorldGenSimulation(2, 2);
		var (plate, terrain) = sim.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(sim.Ball, plate, terrain, spec);
		double[] areas = Array.ConvertAll(sim.Ball.CellIds, SpatialScale.ExactCellAreaKm2);
		int[] cells = Enumerable.Range(0, areas.Length).ToArray();
		double initialLand = cells.Where(i => terrain.HeightM[i] > spec.Terrain.SeaLevelM).Sum(i => areas[i]);
		double volume = cells.Where(i => plate.Crust.Type[i] == CrustType.Continental).Sum(i => areas[i])
			* spec.Evolution.InitialContinentalThicknessKm;
		double supplied = 0;
		for (int round = 1; round <= 80; round++)
		{
			var next = generation.PrepareNext(default);
			generation.Commit(next);
			var surface = next.Round.Candidate.Surface;
			supplied += next.Round.Data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId).AddedKm3;
			Program.Near(next.Round.Candidate.ModuleStates.Find<ArcAccretionState>()?.TotalKm3 ?? 0, supplied, 1e-8, "逐轮地幔支出与累计记录相等");
			Program.Near(surface.ContinentalCrust.Sum(c => c.SolidVolumeKm3) / (volume + supplied), 1, 1e-10, "生产轮基岩、沉积与地幔总体积守恒");
			Program.Near(surface.ContinentalCrust.Sum(c => c.SurfaceLoadKm3) / volume, 0, 1e-11, "累计剥蚀量与沉积库存相等");

			int[] land = cells.Where(i => surface.HeightM[i] > surface.SeaLevelM).OrderBy(i => surface.HeightM[i]).ToArray();
			double landArea = land.Sum(i => areas[i]);
			double lowArea = land.Where(i => surface.HeightM[i] < surface.SeaLevelM + 3000).Sum(i => areas[i]);
			double extremeArea = land.Where(i => surface.HeightM[i] > surface.SeaLevelM + 10000).Sum(i => areas[i]);
			if (round % 20 == 0) Console.WriteLine($"  第 {round} 轮，陆地/初始 {landArea / initialLand:P1}，陆地低于 3 km {lowArea / landArea:P1}，中位 {surface.HeightM[land[land.Length / 2]]:F0} m，峰值 {surface.HeightM[land[^1]]:F0} m，万米以上 {extremeArea / landArea:P2}");
			Program.True(landArea > .5 * initialLand && lowArea > .25 * landArea && extremeArea < .02 * landArea
				&& land.All(i => float.IsFinite(surface.HeightM[i]) && surface.HeightM[i] < surface.SeaLevelM + 15000), $"第 {round} 轮陆地与高原分布异常");
		}
		Program.True(supplied > 0 && supplied <= spec.Evolution.InitialMantleVolumeKm3, "陆缘弧增生不透支地幔");
	}
}
