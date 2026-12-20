using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>Balances prescribed driving turns against continental contact resistance and internal viscous deformation before transport.</summary>
internal sealed class PlateMotionSolver(Ball ball, EvolutionSpec material)
{
	const double LoadTransferKm = 2000;
	// 陆陆接触按整个变形带的宽度分担法向位移，避免细化网格后锁死。
	const double DeformationWidthKm = 1000;
	PlateMechanicalMesh _mesh;
	PlateMotionReconstruction _reconstruction;
	readonly record struct Contact(int A, int B, Vector3 Moment, double Closing,
		double CompressionResistance, double ExtensionResistance);

	internal PlateDeformationMotion Solve(WorldSculptingState source, PlateRotation[] driving, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		var turns = driving.Select(PlateKinematics.TurnVector).ToArray();
		var surface = source.Surface; var owners = surface.PlateOfCell;
		bool hasAnomaly = surface.ContinentalCrust?.Any(column => Math.Abs(column.VolumeKm3
			- material.InitialContinentalThicknessKm * column.AreaKm2) > 1e-7 * column.AreaKm2) == true;
		if (!hasAnomaly && turns.Distinct().Take(2).Count() <= 1) return null;
		_mesh ??= PlateMechanicalMesh.For(ball, cancellation);
		bool hasContactMotion = _mesh.Edges.Any(edge => owners[edge.First] != owners[edge.Second]
			&& surface.CrustTypes[edge.First] == CrustType.Continental && surface.CrustTypes[edge.Second] == CrustType.Continental
			&& Math.Abs(Closing(edge)) > 1e-9);
		if (!hasContactMotion && !hasAnomaly) return null;
		var reconstruction = Volatile.Read(ref _reconstruction);
		if (reconstruction == null || !reconstruction.Matches(owners))
		{
			reconstruction = new PlateMotionReconstruction(_mesh, owners, cancellation);
			Volatile.Write(ref _reconstruction, reconstruction);
		}
		var partition = reconstruction.Partition;
		int count = partition.Areas.Length;
		var damage = source.ModuleStates.Find<PlateDamageState>()?.Values.ToArray() ?? new float[owners.Count];
		var rigidity = PlateMaterialFailure.Rigidity(surface, material, damage);
		var contacts = new List<Contact>();
		var internalWeights = new Dictionary<(int, int), double>();
		var diagonal = new double[3 * count];
		var pressureLoads = PlateGravitationalLoading.Build(_mesh, partition, surface, material);
		if (!hasContactMotion && pressureLoads.All(value => Math.Abs(value) < 1e-20)) return null;
		double transfer = LoadTransferKm / SphericalFbmNoise.WorldRadiusKm;
		for (int node = 0; node < count; node++)
			for (int axis = 0; axis < 3; axis++) diagonal[3 * node + axis] = partition.Areas[node] / (transfer * transfer);
		foreach (var edge in _mesh.Edges)
		{
			int a = partition.NodeOfCell[edge.First], b = partition.NodeOfCell[edge.Second];
			if (a == b) continue;
			double strength = 2 * rigidity[edge.First] * rigidity[edge.Second] / (rigidity[edge.First] + rigidity[edge.Second]);
			if (owners[edge.First] == owners[edge.Second])
			{
				var key = a < b ? (a, b) : (b, a);
				double distance = Math.Max(edge.Distance, partition.Centers[a].DistanceTo(partition.Centers[b]));
				internalWeights[key] = internalWeights.GetValueOrDefault(key) + strength * edge.Length / distance;
			}
			else if (surface.CrustTypes[edge.First] == CrustType.Continental && surface.CrustTypes[edge.Second] == CrustType.Continental)
			{
				var midpoint = (ball.CellDirs[edge.First] + ball.CellDirs[edge.Second]).Normalized();
				var normal = (ball.CellDirs[edge.Second] - ball.CellDirs[edge.First]).Normalized();
				var moment = midpoint.Cross(normal);
				double width = Math.Max(edge.Distance, DeformationWidthKm / SphericalFbmNoise.WorldRadiusKm);
				double resistance = strength * edge.Length / width;
				double continuity = Math.Min(
					PlateMaterialFailure.TensileContinuity(surface, edge.First, material, damage[edge.First]),
					PlateMaterialFailure.TensileContinuity(surface, edge.Second, material, damage[edge.Second]));
				double compression = ContinentalCompression.ContactResistance(ball, surface, edge.First, edge.Second,
					material.InitialContinentalThicknessKm);
				contacts.Add(new(a, b, moment, Closing(edge), resistance * compression, resistance * continuity));
			}
		}
		long timing = WorldBuildProfile.Start();
		var solution = SolveContactBalance(internalWeights, contacts, diagonal, pressureLoads, cancellation);
		WorldBuildProfile.Mark(ref timing, "plate contact balance");
		var actual = new Vector3[count];
		for (int node = 0; node < count; node++) actual[node] = turns[partition.Plates[node]]
			+ new Vector3((float)solution[3 * node], (float)solution[3 * node + 1], (float)solution[3 * node + 2]);
		var motion = reconstruction.Resolve(actual, driving.Length, cancellation);
		WorldBuildProfile.Mark(ref timing, "plate motion reconstruction");
		return motion;

		double Closing(PlateMechanicalMesh.Edge edge)
		{
			var a = ball.CellDirs[edge.First]; var b = ball.CellDirs[edge.Second];
			return (turns[owners[edge.First]] - turns[owners[edge.Second]]).Cross((a + b).Normalized()).Dot((b - a).Normalized());
		}
	}

	static double[] SolveContactBalance(Dictionary<(int, int), double> internalWeights, List<Contact> contacts,
		double[] diagonal, double[] pressureLoads, CancellationToken cancellation)
	{
		var rhs = new double[diagonal.Length];
		// 按求解后的法向运动切换压缩和拉伸阻力，切向保持自由。
		var compressing = contacts.Select(contact => contact.Closing > 0).ToArray();
		var solution = new double[rhs.Length];
		for (int iteration = 0; iteration < 24; iteration++)
		{
			cancellation.ThrowIfCancellationRequested();
			long timing = WorldBuildProfile.Start();
			var assembled = new SparseQuadraticBuilder(diagonal);
			foreach (var ((a, b), weight) in internalWeights)
				for (int axis = 0; axis < 3; axis++)
					assembled.AddOuterProduct(weight, [3 * a + axis, 3 * b + axis], [1, -1]);
			pressureLoads.CopyTo(rhs, 0);
			for (int index = 0; index < contacts.Count; index++)
			{
				var contact = contacts[index];
				double resistance = compressing[index] ? contact.CompressionResistance : contact.ExtensionResistance;
				if (resistance == 0) continue;
				AddContact(assembled, contact, resistance, rhs);
			}
			var system = assembled.Build(SparseQuadraticSystem.Preconditioner.IncompleteLDL);
			WorldBuildProfile.Mark(ref timing, "plate contact matrix");
			var result = system.Solve(rhs, solution, 512, 1e-7, cancellation);
			if (timing != 0) WorldBuildProfile.Mark(ref timing, $"plate contact solve ({result.Iterations})");
			if (!result.Converged) throw new InvalidOperationException($"板块运动响应未收敛，残差 {result.RelativeResidual:G3}。");
			bool changed = false;
			for (int index = 0; index < contacts.Count; index++)
			{
				var contact = contacts[index];
				if (contact.CompressionResistance == contact.ExtensionResistance) continue;
				double closing = contact.Closing;
				for (int axis = 0; axis < 3; axis++) closing += contact.Moment[axis] * (solution[3 * contact.A + axis] - solution[3 * contact.B + axis]);
				if (Math.Abs(closing) <= 1e-9 || compressing[index] == (closing > 0)) continue;
				compressing[index] = closing > 0; changed = true;
			}
			if (!changed) return solution;
		}
		throw new InvalidOperationException("板块运动接触状态未收敛。");
	}

	static void AddContact(SparseQuadraticBuilder matrix, Contact contact, double resistance, double[] rhs)
	{
		int a = 3 * contact.A, b = 3 * contact.B;
		var m = contact.Moment;
		ReadOnlySpan<int> indices = [a, a + 1, a + 2, b, b + 1, b + 2];
		ReadOnlySpan<double> coefficients = [m.X, m.Y, m.Z, -m.X, -m.Y, -m.Z];
		matrix.AddOuterProduct(resistance, indices, coefficients);
		for (int i = 0; i < indices.Length; i++)
			rhs[indices[i]] -= resistance * contact.Closing * coefficients[i];
	}
}
