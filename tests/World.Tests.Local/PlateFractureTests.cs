using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;
using H3 = World.Utils.H3.H3;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Tests;

internal static class PlateFractureTests
{
	internal static void SpringSolverMatchesKnownSolution()
	{
		var system = new SparseSpringSystem(new[] { 1d, 1d }, new[] { new SparseSpringSystem.Edge(0, 1, 2) });
		var solution = new double[2];
		var result = system.Solve(new[] { 8d, -7d }, solution, 20, 1e-10, default);
		Program.True(result.Converged && result.RelativeResidual < 1e-10, "Published solve satisfies its actual residual");
		Program.Near(solution[0], 2, 1e-10, "first unknown");
		Program.Near(solution[1], -1, 1e-10, "second unknown");
		using var canceled = new CancellationTokenSource(); canceled.Cancel();
		Program.Throws(() => system.Solve(new[] { 8d, -7d }, solution, 20, 1e-10, canceled.Token), "Canceled solve stops");
		var cycle = new SparseSpringSystem(new[] { 1d, 1d, 1d, 1d }, new[] {
			new SparseSpringSystem.Edge(0, 1, 2), new SparseSpringSystem.Edge(1, 2, 3),
			new SparseSpringSystem.Edge(2, 3, 2), new SparseSpringSystem.Edge(3, 0, 4) });
		var limited = cycle.Solve(new[] { 8d, -7d, 2d, 3d }, new double[4], 1, 1e-12, default);
		Program.True(!limited.Converged, "An iteration budget cannot publish a false convergence");
	}

	internal static void SharedRotationAndUnloadedPlateDoNotFail()
	{
		var ball = new Ball(1, 2);
		var mesh = new PlateMechanicalMesh(ball);
		int[] owners = ball.CellDirs.Select(p => p.Y > 0 ? 0 : 1).ToArray();
		var rotations = Enumerable.Range(0, 2).Select(id => new PlateRotation(id, new SpherePointD(0, 1, 0), .3)).ToArray();
		var loads = PlateBoundaryLoading.Build(mesh, owners, rotations, default);
		var stress = new PlateStressSolver(mesh).Solve(owners, Enumerable.Repeat(1d, owners.Length).ToArray(), loads, default);
		var damage = new float[owners.Length];
		PlateMaterialFailure.Accumulate(damage, stress, default);
		Program.True(stress.Converged && stress.Stresses.All(s => s.Tensile == 0) && damage.All(d => d == 0),
			"Common rotation cannot create internal stress or fatigue");
		Array.Fill(owners, 0);
		loads = PlateBoundaryLoading.Build(mesh, owners, rotations, default);
		stress = new PlateStressSolver(mesh).Solve(owners, Enumerable.Repeat(1d, owners.Length).ToArray(), loads, default);
		Program.True(new PlateRift(mesh).Find(owners, stress, damage, default) == null,
			"Even a global plate stays intact in the absence of loads");
	}

	internal static void OpposingLoadsProduceAContinuousFracture()
	{
		var ball = new Ball(2, 2);
		var mesh = new PlateMechanicalMesh(ball);
		int[] owners = ball.CellDirs.Select(p => p.X > 0 ? 0 : p.Y > 0 ? 1 : 2).ToArray();
		var rotations = new[] { Turn(0, Vector3.Back, 0), Turn(1, Vector3.Back, .8), Turn(2, Vector3.Back, -.8) };
		var loads = PlateBoundaryLoading.Build(mesh, owners, rotations, default);
		var stress = new PlateStressSolver(mesh).Solve(owners, Enumerable.Repeat(.2d, owners.Length).ToArray(), loads, default);
		Program.True(stress.Converged, "Opposing boundary loads converge");
		var damage = new float[owners.Length];
		for (int round = 0; round < 80; round++) PlateMaterialFailure.Accumulate(damage, stress, default);
		var proposal = new PlateRift(mesh).Find(owners, stress, damage, default);
		Console.WriteLine($"  loaded hemisphere: max strain {stress.Stresses.Max(s => s.Tensile):F4}, failed cells {damage.Count(d => d >= .9f)}, proposal {proposal?.ParentId}");
		Program.True(proposal is { ParentId: 0 }, "A loaded large plate fractures without an area cutoff");
		CheckSeam(mesh, owners, proposal);
		var compression = rotations.Select(r => new PlateRotation(r.PlateId, r.Axis, -r.AngleRadians)).ToArray();
		var compressed = new PlateStressSolver(mesh).Solve(owners, Enumerable.Repeat(.2d, owners.Length).ToArray(),
			PlateBoundaryLoading.Build(mesh, owners, compression, default), default);
		int center = BallGeoIndex.CellAt(ball, Vector3.Right);
		Program.True(compressed.Stresses[compressed.NodeOfCell[center]].Normal(Vector3.Up) <= 0,
			"Reversing boundary pull to compression must not retain a tensile central seam");
	}

	internal static void NarrowNeckConcentratesLoad()
	{
		var ball = new Ball(2, 2);
		var mesh = new PlateMechanicalMesh(ball);
		var rotations = new[] { Turn(0, Vector3.Up, 0), Turn(1, Vector3.Up, -.35), Turn(2, Vector3.Up, .35) };
		var narrow = Owners(.075);
		var wide = Owners(.23);
		PlateStressSolver.Field Solve(int[] owners) => new PlateStressSolver(mesh).Solve(owners,
			Enumerable.Repeat(.2d, owners.Length).ToArray(), PlateBoundaryLoading.Build(mesh, owners, rotations, default), default);
		var thinStress = Solve(narrow); var wideStress = Solve(wide);
		float Neck(PlateStressSolver.Field field, int[] owners) => Enumerable.Range(0, owners.Length)
			.Where(i => owners[i] == 0 && Math.Abs(ball.CellDirs[i].Z) < .15f)
			.Max(i => field.Stresses[field.NodeOfCell[i]].Normal(Vector3.Back));
		float thin = Neck(thinStress, narrow), broad = Neck(wideStress, wide);
		Console.WriteLine($"  neck strain thin {thin:F4}, wide {broad:F4}, fraction {(double)narrow.Count(p => p == 0) / narrow.Length:F3}");
		Program.True(thinStress.Converged && wideStress.Converged && thin > broad * 1.1,
			"A narrower connection concentrates more tensile load under the same boundary motion");
		Program.True(narrow.Count(p => p == 0) < .26 * narrow.Length, "Fixture is below the obsolete global-area cutoff");
		var damage = new float[narrow.Length];
		for (int round = 0; round < 80; round++) PlateMaterialFailure.Accumulate(damage, thinStress, default);
		var proposal = new PlateRift(mesh).Find(narrow, thinStress, damage, default);
		Program.True(proposal is { ParentId: 0 }, "A small loaded plate can fracture through its connection");
		CheckSeam(mesh, narrow, proposal);

		int[] Owners(double neck)
			=> ball.CellDirs.Select(p =>
			{
				double longitude = Math.Atan2(p.Z, p.X), latitude = Math.Asin(p.Y);
				bool lobe = Math.Pow(Math.Abs(longitude) - .45, 2) + latitude * latitude < .3 * .3;
				bool bridge = Math.Abs(longitude) < .45 && Math.Abs(latitude) < neck;
				return p.X > 0 && (lobe || bridge) ? 0 : p.Z > 0 ? 1 : 2;
			}).ToArray();
	}

	internal static void DamageFollowsMaterialAndCandidatesAreImmutable()
	{
		var source = new PlateDamageState(new[] { .1f, .8f, .4f });
		var damage = PlateMaterialFailure.Transport(source, new[] { 1, 2, 0 }, null,
			new SculptingCrustContact[3], default);
		Program.True(damage.SequenceEqual(new[] { .8f, .4f, .1f }), "Damage follows the material sampling ledger");
		damage[0] = 0;
		Program.True(source.Values[1] == .8f, "A candidate cannot mutate committed damage");
		var failed = new PlateStressSolver.Field(new[] { 0, 0, 0 }, new Vector3[1],
			new[] { new PlateStressSolver.Stress(Vector3.Up, Vector3.Back, 10, 10, 0) }, false, 256, .1);
		var before = (float[])damage.Clone();
		PlateMaterialFailure.Accumulate(damage, failed, default);
		Program.True(damage.SequenceEqual(before), "An unconverged stress solve cannot grow damage");
	}

	internal static void FractureCommitPreservesSurfaceAndTransfersElevation()
	{
		var ball = new Ball(2, 2);
		var mesh = new PlateMechanicalMesh(ball);
		int[] owners = ball.CellDirs.Select(p => p.X > 0 ? 0 : p.Y > 0 ? 1 : 2).ToArray();
		var rotations = new[] { Turn(0, Vector3.Back, 0), Turn(1, Vector3.Back, .8), Turn(2, Vector3.Back, -.8) };
		var field = new PlateStressSolver(mesh).Solve(owners, Enumerable.Repeat(.2d, owners.Length).ToArray(),
			PlateBoundaryLoading.Build(mesh, owners, rotations, default), default);
		var damage = new float[owners.Length];
		for (int round = 0; round < 80; round++) PlateMaterialFailure.Accumulate(damage, field, default);
		var proposal = new PlateRift(mesh).Find(owners, field, damage, default);
		Program.True(proposal is { ParentId: 0 }, "Fixture has a mechanically derived fracture");
		var source = OceanState(ball, owners, 3);
		var data = TopologyData(source, rotations, proposal, damage);
		new PlateTopologyModule(ball).Execute(data, default); data.CloseModule();
		var result = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
		Program.True(result.FracturedParent == 0 && result.Plates.Count == 4
			&& result.Surface.HeightM.SequenceEqual(source.Surface.HeightM)
			&& result.Surface.CrustTypes.SequenceEqual(source.Surface.CrustTypes)
			&& source.Surface.PlateOfCell.SequenceEqual(owners), "Committing a fracture changes identities without carving or mutating the source");
		var parent = PlateKinematics.TurnVector(result.Plates[0].RotationOverride);
		var child = PlateKinematics.TurnVector(result.Plates[3].RotationOverride);
		double parentArea = 0, childArea = 0;
		for (int cell = 0; cell < owners.Length; cell++)
		{
			if (result.Surface.PlateOfCell[cell] == 0) parentArea += mesh.Area[cell];
			if (result.Surface.PlateOfCell[cell] == 3) childArea += mesh.Area[cell];
		}
		Program.True(parent.Length() > 0 && child.Length() > 0
			&& (parent * (float)parentArea + child * (float)childArea).Length() < 1e-6,
			"Released responses preserve the original area-weighted rotation vector");
		var elevations = PlateElevationState.FromSurface(source.Surface, default);
		var written = SculptingElevationWriteback.Apply(ball, elevations, source.Surface, result.Surface, result.Plates,
			owners, Enumerable.Range(0, owners.Length).ToArray(), new bool[owners.Length], default);
		int transferred = -1;
		for (int cell = 0; cell < owners.Length; cell++) if (result.Surface.PlateOfCell[cell] == 3) { transferred = cell; break; }
		Program.True(transferred >= 0 && written.TryGet(3, transferred, CrustType.Oceanic, out float height) && height == -2600
			&& !written.TryGet(0, transferred, CrustType.Oceanic, out _)
			&& elevations.TryGet(0, transferred, CrustType.Oceanic, out _), "The new identity owns its elevation while the source snapshot stays intact");
		var nextSource = new WorldSculptingState(source.WorldId, ball.Res, ball.Radius, result.Plates, result.Surface, written);
		var nextData = new SculptingData(nextSource, new WorldSculptingRound(2));
		nextData.BeginModule(PlateMovementModule.ModuleId, Array.Empty<string>());
		new PlateMovementModule(rotations).Execute(nextData, default); nextData.CloseModule();
		var moved = nextData.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		double opened = 0, closed = 0;
		foreach (var edge in mesh.Edges)
		{
			int first = result.Surface.PlateOfCell[edge.First], second = result.Surface.PlateOfCell[edge.Second];
			if (!(first == 0 && second == 3 || first == 3 && second == 0)) continue;
			float motion = SculptingBoundaryMotion.NormalMotion(ball, edge.First, edge.Second, first, second, moved.InverseSurfaceMoves);
			opened += edge.Length * Math.Max(0, motion); closed += edge.Length * Math.Max(0, -motion);
		}
		Program.True(opened > 0 && closed < .1 * opened, "The actual next-round rotations open the accepted seam");
	}

	internal static void DetachedResolvedFragmentsRetainIdentity()
	{
		var ball = new Ball(2, 2);
		int[] owners = ball.CellDirs.Select(p => p.X > .9f || p.Z > .97f ? 0 : 1).ToArray();
		var source = OceanState(ball, owners, 2);
		var rotations = new[] { Turn(0, Vector3.Up, 0), Turn(1, Vector3.Up, 0) };
		var data = TopologyData(source, rotations, null, new float[owners.Length]);
		new PlateTopologyModule(ball).Execute(data, default); data.CloseModule();
		var result = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
		Program.True(result.Plates.Count == 3 && result.Surface.PlateOfCell.Count(id => id == 0 || id == 2) == owners.Count(id => id == 0),
			"Resolved detached material becomes an independent plate instead of being given to a neighbor");
		Program.True(result.Surface.PlateOfCell.Any(id => id == 2) && result.Plates[2].RotationOverride.AngleRadians == 0,
			"Detachment alone does not invent a separation velocity");
	}

	internal static void ThicknessAndResolutionControlTheMechanicalResponse()
	{
		float previous = 0;
		foreach (int resolution in new[] { 1, 2, 3 })
		{
			var ball = new Ball(resolution, 2); var mesh = new PlateMechanicalMesh(ball);
			int[] owners = ball.CellDirs.Select(p => p.X > .4f ? 0 : p.Y > 0 ? 1 : 2).ToArray();
			var rotations = new[] { Turn(0, Vector3.Back, 0), Turn(1, Vector3.Back, .1), Turn(2, Vector3.Back, -.1) };
			var loads = PlateBoundaryLoading.Build(mesh, owners, rotations, default);
			var solver = new PlateStressSolver(mesh);
			var thin = solver.Solve(owners, Enumerable.Repeat(.2d, owners.Length).ToArray(), loads, default);
			var thick = solver.Solve(owners, Enumerable.Repeat(1d, owners.Length).ToArray(), loads, default);
			int center = BallGeoIndex.CellAt(ball, Vector3.Right);
			float strain = thin.Stresses[thin.NodeOfCell[center]].Normal(Vector3.Up);
			float supported = thick.Stresses[thick.NodeOfCell[center]].Normal(Vector3.Up);
			Console.WriteLine($"  res{resolution} central strain thin {strain:F5}, thick {supported:F5}, nodes {thin.Response.Length}");
			Program.True(thin.Converged && thick.Converged && strain > supported && strain > 0,
				"Thicker material reduces strain under identical boundary loading");
			if (previous > 0) Program.True(strain / previous is > .5f and < 2f, "Refinement must not multiply central strain by the grid-resolution ratio");
			previous = strain;
		}
	}

	internal static void CandidateDamageCommitsAtomically()
	{
		var spec = new WorldSpec { Seed = 42 };
		var simulation = new WorldGenSimulation(1, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var first = generation.PrepareNext(default);
		var retry = generation.PrepareNext(default);
		var original = first.Round.Source;
		Program.True(original.ModuleStates.Find<PlateDamageState>() == null
			&& first.Round.Candidate.ModuleStates.Find<PlateDamageState>().Values.SequenceEqual(retry.Round.Candidate.ModuleStates.Find<PlateDamageState>().Values),
			"Uncommitted retries have identical damage and keep their source unchanged");
		generation.Commit(first);
		var committedDamage = first.Round.Candidate.ModuleStates.Find<PlateDamageState>();
		var before = committedDamage.Values.ToArray();
		using var cancellation = new CancellationTokenSource();
		Program.Throws(() => generation.PrepareNext(cancellation.Token, module =>
		{
			if (module == PlateTopologyModule.ModuleId) cancellation.Cancel();
		}), "Canceling after mechanics discards the whole candidate");
		Program.True(generation.CompletedRounds == 1 && committedDamage.Values.SequenceEqual(before),
			"Cancellation after damage accumulation cannot change committed material");
	}

	static WorldSculptingState OceanState(Ball ball, int[] owners, int plateCount)
	{
		var plates = Enumerable.Range(0, plateCount).Select(id => new SculptingPlateState(id, 3,
			new SpherePointD(1, 0, 0), RotationD.Identity)).ToArray();
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, owners, Enumerable.Repeat(-2600f, owners.Length),
			Enumerable.Repeat(CrustType.Oceanic, owners.Length), Enumerable.Repeat(-1, owners.Length), Array.Empty<CrustProvince>(),
			plates.Select(plate => plate.Orientation), 0);
		return new WorldSculptingState(Guid.NewGuid(), ball.Res, ball.Radius, plates, surface);
	}

	static SculptingData TopologyData(WorldSculptingState source, PlateRotation[] rotations, PlateRift.Proposal proposal, float[] damage)
	{
		var data = new SculptingData(source, new WorldSculptingRound(1));
		data.BeginModule(PlateMovementModule.ModuleId, Array.Empty<string>());
		data.Write(new PlateMovementResult(source, data.Round, source.Plates, rotations)); data.CloseModule();
		data.BeginModule(SculptingSurfaceTransportModule.ModuleId, Array.Empty<string>());
		data.Write(new SculptingSurfaceTransportModule.Result(source, data.Round, source.Surface,
			new SculptingCrustContact[source.Surface.CellCount], Enumerable.Range(0, source.Surface.CellCount).ToArray(), null,
			source.Surface.PlateOfCell, PlateElevationState.FromSurface(source.Surface, default), new bool[source.Surface.CellCount]));
		data.CloseModule();
		data.BeginModule(PlateMechanicsModule.ModuleId, Array.Empty<string>());
		data.Write(new PlateMechanicsModule.Result(source, data.Round, new PlateDamageState(damage), proposal, 0, 0, 0));
		data.CloseModule();
		data.BeginModule(PlateTopologyModule.ModuleId, new[] { PlateMovementModule.ModuleId, SculptingSurfaceTransportModule.ModuleId, PlateMechanicsModule.ModuleId });
		return data;
	}

	static PlateRotation Turn(int id, Vector3 axis, double angle) => new(id, new SpherePointD(axis.X, axis.Y, axis.Z), angle);

	static void CheckSeam(PlateMechanicalMesh mesh, int[] owners, PlateRift.Proposal proposal)
	{
		var graph = new Dictionary<int, List<int>>();
		foreach (var item in mesh.Edges.Select((edge, index) => (edge, index)))
		{
			var edge = item.edge;
			if (owners[edge.First] != proposal.ParentId || owners[edge.Second] != proposal.ParentId
				|| proposal.Division.ChildCells.Contains(edge.First) == proposal.Division.ChildCells.Contains(edge.Second)) continue;
			var (first, second) = mesh.Corners(item.index);
			Add(first, second); Add(second, first);
		}
		Program.True(graph.Count > 0 && graph.Values.Count(neighbors => neighbors.Count == 1) == 2
			&& graph.Values.All(neighbors => neighbors.Count <= 2), "Fracture has two tips and no branches");
		var visited = new HashSet<int>(); var queue = new Queue<int>(); queue.Enqueue(graph.Keys.Min());
		while (queue.TryDequeue(out int vertex))
			if (visited.Add(vertex)) foreach (int next in graph[vertex]) queue.Enqueue(next);
		Program.True(visited.Count == graph.Count, "All fracture segments form one connected seam");
		void Add(int from, int to)
		{
			if (!graph.TryGetValue(from, out var neighbors)) graph.Add(from, neighbors = new List<int>());
			neighbors.Add(to);
		}
	}
}
