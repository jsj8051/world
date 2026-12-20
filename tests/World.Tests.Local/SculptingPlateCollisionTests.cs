using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;
using H3 = World.Utils.H3.H3;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Tests;

internal static class SculptingPlateCollisionTests
{
	internal static void RepeatedMovementKeepsPlateTerritoriesConnected()
	{
		var simulation = new WorldGenSimulation(2, 2f);
		var spec = new WorldSpec { Seed = 42 };
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var ball = simulation.Ball;
		var state = WorldSculptingStateFactory.FromSurface(ball, plate.Plates, plate.PlateOfCell,
			plate.Crust, terrain.HeightM, 0, Guid.NewGuid());
		int[] owners = plate.PlateOfCell;
		// 保持每轮 0.1 弧度的快速搬运压力测试，让板块边界跨越多个格子。
		var movement = new PlateMovementModule(WorldSculptingGeneration.BuildRotationPlan(plate.Plates,
			new EvolutionSpec { LegacyOmegaScaleRadPerMa = 1 }));
		var transport = new SculptingSurfaceTransportModule(ball, 1500);
		double initialVolume = Enumerable.Range(0, owners.Length)
			.Where(cell => state.Surface.CrustTypes[cell] == CrustType.Continental)
			.Sum(cell => SpatialScale.ExactCellAreaKm2(ball.CellIds[cell])) * spec.Evolution.InitialContinentalThicknessKm;
		for (int round = 1; round <= 24; round++)
		{
			var result = RunTransport(ball, state, movement, transport, round)
				.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
			if (round == 24)
			{
				var repeat = RunTransport(ball, state, movement, transport, round)
					.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
				Program.True(result.Surface.PlateOfCell.SequenceEqual(repeat.Surface.PlateOfCell)
					&& result.Surface.HeightM.SequenceEqual(repeat.Surface.HeightM), "碎片归并重试保持确定性");
			}
			state = new WorldSculptingState(state.WorldId, ball.Res, ball.Radius, result.Plates, result.Surface);
			Program.Near(state.Surface.ContinentalCrust.Sum(column => column.VolumeKm3) / initialVolume,
				1, 1e-10, "板块归属调整后陆壳体积守恒");
			var visited = new bool[owners.Length];
			var components = new int[state.Plates.Count];
			var queue = new Queue<int>();
			for (int start = 0; start < owners.Length; start++)
			{
				if (visited[start]) continue;
				int owner = state.Surface.PlateOfCell[start];
				components[owner]++;
				visited[start] = true;
				queue.Enqueue(start);
				while (queue.TryDequeue(out int cell))
					foreach (int neighbor in ball.CellNeighbors[cell])
					{
						if (visited[neighbor] || state.Surface.PlateOfCell[neighbor] != owner) continue;
						visited[neighbor] = true;
						queue.Enqueue(neighbor);
					}
			}
			Program.True(components.All(count => count <= 1),
				$"第 {round} 轮板块运动应保持领地连通，实际分量 {string.Join(", ", components)}");
		}
	}

	internal static void CollisionCanConsumeEntirePlate()
	{
		var ball = new Ball(0, 2f);
		int island = Array.FindIndex(ball.CellDirs, point => point.X > .9f && Math.Abs(point.Y) < .2f);
		int[] owners = ball.CellDirs.Select((_, cell) => cell == island ? 0 : 1).ToArray();
		var state = OceanWorld(ball, owners, new[] { new SpherePointD(1, 0, 0), new SpherePointD(-1, 0, 0) });
		var north = new SpherePointD(0, 1, 0);
		var movement = new PlateMovementModule(new[] { new PlateRotation(0, north, .85), new PlateRotation(1, north, 0) });
		var data = RunTransport(ball, state, movement, new SculptingSurfaceTransportModule(ball, 1500), 1);
		var result = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		Program.True(!result.SampledCells.Contains(island)
			&& data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId).Plates[0].IsExtinct
			&& data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId).Surface.PlateOfCell.All(owner => owner == 1),
			"最后一个源格被实际碰撞消耗后，板块当轮消亡");
	}

	internal static void SharedRotationHasNoCollision()
	{
		var ball = new Ball(1, 2f);
		int[] owners = ball.CellDirs.Select(direction => direction.Y > .40f ? 0 : 1).ToArray();
		var state = OceanWorld(ball, owners, new[] { new SpherePointD(0, 1, 0), new SpherePointD(0, -1, 0) });
		var movement = new PlateMovementModule(new[]
		{
			new PlateRotation(0, new SpherePointD(0, 1, 0), .1),
			new PlateRotation(1, new SpherePointD(0, 1, 0), .1),
		});
		var data = RunTransport(ball, state, movement, new SculptingSurfaceTransportModule(ball, 1500), 2);
		var result = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		Program.True(result.Coverage.Collisions.All(impact => impact == null) && data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId).Plates.All(plate => !plate.IsExtinct)
			&& result.Contacts.All(contact => contact == SculptingCrustContact.None),
			"共同旋转保持板块领地，H3 落格竞争不制造碰撞");
	}

	internal static void OpposingMotionDoesNotMergePlates()
	{
		var ball = new Ball(2, 2f);
		int[] owners = ball.CellDirs.Select(point => point.X > .86f ? 0 : 1).ToArray();
		var state = OceanWorld(ball, owners, new[] { new SpherePointD(1, 0, 0), new SpherePointD(-1, 0, 0) });
		var axis = new SpherePointD(0, 1, 0);
		var movement = new PlateMovementModule(new[] { new PlateRotation(0, axis, .015), new PlateRotation(1, axis, -.015) });
		var data = RunTransport(ball, state, movement, new SculptingSurfaceTransportModule(ball, 1500), 1);
		var transport = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var topology = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
		Program.True(transport.Coverage.Collisions.Count(impact => impact != null) > .025 * owners.Count(owner => owner == 0),
			"相向运动覆盖足够多的碰撞格，满足合并的接触面积条件");
		Program.True(topology.Plates.All(plate => !plate.IsExtinct) && topology.Surface.PlateOfCell.Contains(0),
			"相对转角虽小，方向相反的板块仍各自运动");
	}

	internal static void CompatibleContactMergesPlateTerritories()
	{
		var ball = new Ball(2, 2f);
		int[] owners = ball.CellDirs.Select(point => point.X > .86f ? 0 : 1).ToArray();
		float[] heights = owners.Select(owner => owner == 0 ? -550f : -1300f).ToArray();
		var state = OceanWorld(ball, owners, new[] { new SpherePointD(1, 0, 0), new SpherePointD(-1, 0, 0) }, heights);
		var axis = new SpherePointD(0, 1, 0);
		var movement = new PlateMovementModule(new[] { new PlateRotation(0, axis, .05), new PlateRotation(1, axis, .02) });
		var data = RunTransport(ball, state, movement, new SculptingSurfaceTransportModule(ball, 1500), 1);
		var transportResult = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var result = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
		Program.True(transportResult.Coverage.Collisions.Any(impact => impact != null) && transportResult.ContactOwners.Contains(0) && result.Plates[0].IsExtinct
			&& result.Surface.PlateOfCell.All(owner => owner == 1), "相近运动且广泛碰撞时合并两个仍有地表的板块");
		Program.True(result.Plates[1].RotationOverride is { AngleRadians: > .02 and < .05 },
			"合并后按面积合成下一轮运动，同时保留本轮接触记录");
		var merged = SculptingElevationWriteback.Apply(ball, transportResult.SourceElevations, result.Surface, result.Surface,
			result.Plates, transportResult.ContactOwners, transportResult.SampledCells, transportResult.MissingLocalElevations, CancellationToken.None);
		int interior = Array.FindIndex(ball.CellDirs, point => point.X > .99f);
		Program.True(merged.TryGet(1, interior, CrustType.Oceanic, out float inherited) && inherited > -560
			&& !merged.TryGet(0, interior, CrustType.Oceanic, out _)
			&& transportResult.SourceElevations.TryGet(0, interior, CrustType.Oceanic, out float original) && original == -550,
			"合并把较浅的地形写进接收板块，释放消亡板块的高程并保留旧快照");
	}

	static WorldSculptingState OceanWorld(Ball ball, int[] owners, SpherePointD[] seeds, float[] heights = null)
	{
		var plates = seeds.Select((seed, id) => new SculptingPlateState(id, 3, seed, RotationD.Identity)).ToArray();
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners, heights ?? Enumerable.Repeat(-2600f, owners.Length),
			Enumerable.Repeat(CrustType.Oceanic, owners.Length), Enumerable.Repeat(-1, owners.Length),
			Array.Empty<CrustProvince>(), plates.Select(plate => plate.Orientation), 0);
		return new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, plates, surface);
	}

	static SculptingData RunTransport(Ball ball, WorldSculptingState state, PlateMovementModule movement,
		SculptingSurfaceTransportModule transport, int round)
	{
		var data = new SculptingData(state, new WorldSculptingRound(round));
		data.BeginModule(PlateMovementModule.ModuleId, Array.Empty<string>());
		movement.Execute(data, CancellationToken.None);
		data.CloseModule();
		data.BeginModule(SculptingSurfaceTransportModule.ModuleId, new[] { PlateMovementModule.ModuleId });
		transport.Execute(data, CancellationToken.None);
		data.CloseModule();
		PlateRoundTestSteps.ResolveTopology(data, ball);
		return data;
	}
}
