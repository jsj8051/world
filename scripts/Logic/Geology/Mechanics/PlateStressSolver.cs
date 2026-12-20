using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Utils;

namespace World.Logic;

/// <summary>Screened rotational-compliance membrane on connected plate patches. Constant rotation has zero strain.</summary>
internal sealed class PlateStressSolver(PlateMechanicalMesh mesh)
{
	const double LoadTransferKm = 8000;
	internal readonly record struct Stress(Vector3 AxisU, Vector3 AxisV, float UU, float VV, float UV)
	{
		internal float Tensile => Math.Max(0, .5f * (UU + VV)
			+ MathF.Sqrt(.25f * (UU - VV) * (UU - VV) + UV * UV));
		internal float Normal(Vector3 normal)
		{
			float u = normal.Dot(AxisU), v = normal.Dot(AxisV);
			return UU * u * u + VV * v * v + 2 * UV * u * v;
		}
	}
	internal sealed record Field(int[] NodeOfCell, Vector3[] Response, Stress[] Stresses,
		bool Converged, int Iterations, double RelativeResidual);
	sealed class Node(int plate)
	{
		internal readonly int Plate = plate;
		internal double Area;
		internal Vector3 Center, Load;
	}

	/// <summary>Recover strain from a motion already resolved by contact equilibrium; do not solve a second unrelated displacement field.</summary>
	internal Field RecoverMotion(IReadOnlyList<int> owners, Vector3[] cellTurns, CancellationToken cancellation)
	{
		var partition = new PlateMechanicalPartition(mesh, owners, cancellation);
		var nodes = new List<Node>(); var response = new Vector3[partition.Areas.Length];
		var sumX = new double[response.Length]; var sumY = new double[response.Length]; var sumZ = new double[response.Length];
		for (int node = 0; node < response.Length; node++) nodes.Add(new Node(partition.Plates[node])
			{ Area = partition.Areas[node], Center = partition.Centers[node] });
		for (int cell = 0; cell < owners.Count; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			int node = partition.NodeOfCell[cell]; double area = mesh.Area[cell];
			sumX[node] += cellTurns[cell].X * area; sumY[node] += cellTurns[cell].Y * area; sumZ[node] += cellTurns[cell].Z * area;
		}
		for (int node = 0; node < response.Length; node++) response[node] = new Vector3(
			(float)(sumX[node] / nodes[node].Area), (float)(sumY[node] / nodes[node].Area), (float)(sumZ[node] / nodes[node].Area));
		var pairs = new HashSet<(int, int)>(); var edges = new List<SparseSpringSystem.Edge>();
		foreach (var edge in mesh.Edges)
		{
			int a = partition.NodeOfCell[edge.First], b = partition.NodeOfCell[edge.Second];
			if (a == b || owners[edge.First] != owners[edge.Second]) continue;
			if (a > b) (a, b) = (b, a);
			if (pairs.Add((a, b))) edges.Add(new(a, b, 1));
		}
		return new(partition.NodeOfCell, response, RecoverStress(nodes, edges.ToArray(), response), true, 0, 0);
	}

	internal Field Solve(IReadOnlyList<int> owners, double[] rigidity, Vector3[] loads, CancellationToken cancellation)
	{
		var partition = new PlateMechanicalPartition(mesh, owners, cancellation);
		var nodeOf = partition.NodeOfCell;
		var nodes = new List<Node>();
		for (int node = 0; node < partition.Areas.Length; node++) nodes.Add(new Node(partition.Plates[node])
			{ Area = partition.Areas[node], Center = partition.Centers[node] });
		for (int cell = 0; cell < owners.Count; cell++) nodes[nodeOf[cell]].Load += loads[cell];
		// The uniform response of each plate is an analytically known rigid mode: L*c = 0,
		// M*c is proportional to area. Remove it before iteration; strains and released relative turns are unchanged.
		var totals = new Dictionary<int, (double Area, Vector3 Load)>();
		foreach (var node in nodes)
		{
			var total = totals.GetValueOrDefault(node.Plate);
			totals[node.Plate] = (total.Area + node.Area, total.Load + node.Load);
		}
		foreach (var node in nodes)
		{
			var total = totals[node.Plate];
			node.Load -= total.Load * (float)(node.Area / total.Area);
		}
		var weights = new Dictionary<(int, int), double>();
		foreach (var edge in mesh.Edges)
		{
			int a = nodeOf[edge.First], b = nodeOf[edge.Second];
			if (a == b || owners[edge.First] != owners[edge.Second]) continue;
			if (a > b) (a, b) = (b, a);
			double distance = Math.Max(edge.Distance, nodes[a].Center.DistanceTo(nodes[b].Center));
			double strength = 2 * rigidity[edge.First] * rigidity[edge.Second] / (rigidity[edge.First] + rigidity[edge.Second]);
			var key = (a, b);
			weights[key] = weights.GetValueOrDefault(key) + strength * edge.Length / distance;
		}
		var edges = weights.Select(entry => new SparseSpringSystem.Edge(entry.Key.Item1, entry.Key.Item2, entry.Value)).ToArray();
		double transfer = LoadTransferKm / SphericalFbmNoise.WorldRadiusKm;
		var system = new SparseSpringSystem(nodes.Select(node => node.Area / (transfer * transfer)).ToArray(), edges);
		var response = new Vector3[nodes.Count];
		var rhs = new double[nodes.Count];
		var solution = new double[nodes.Count];
		bool converged = true;
		int iterations = 0;
		double residual = 0;
		for (int axis = 0; axis < 3; axis++)
		{
			for (int i = 0; i < nodes.Count; i++) rhs[i] = nodes[i].Load[axis];
			var result = system.Solve(rhs, solution, 256, 1e-5, cancellation);
			converged &= result.Converged;
			iterations = Math.Max(iterations, result.Iterations);
			residual = Math.Max(residual, result.RelativeResidual);
			for (int i = 0; i < nodes.Count; i++) response[i][axis] = (float)solution[i];
		}
		return new(nodeOf, response, RecoverStress(nodes, edges, response), converged, iterations, residual);
	}

	static Stress[] RecoverStress(List<Node> nodes, SparseSpringSystem.Edge[] edges, Vector3[] response)
	{
		int count = nodes.Count;
		var u = new Vector3[count];
		var v = new Vector3[count];
		var xx = new double[count]; var xy = new double[count]; var yy = new double[count];
		var dx = new Vector3[count]; var dy = new Vector3[count];
		for (int i = 0; i < count; i++)
		{
			var center = nodes[i].Center;
			u[i] = center.Cross(MathF.Abs(center.Y) < .9f ? Vector3.Up : Vector3.Right).Normalized();
			v[i] = center.Cross(u[i]);
		}
		foreach (var edge in edges) { Add(edge.First, edge.Second); Add(edge.Second, edge.First); }
		var stress = new Stress[count];
		for (int i = 0; i < count; i++)
		{
			double determinant = xx[i] * yy[i] - xy[i] * xy[i];
			Vector3 du = Vector3.Zero, dv = Vector3.Zero;
			if (determinant > 1e-12)
			{
				du = (dx[i] * (float)yy[i] - dy[i] * (float)xy[i]) / (float)determinant;
				dv = (dy[i] * (float)xx[i] - dx[i] * (float)xy[i]) / (float)determinant;
			}
			else if (xx[i] + yy[i] > 1e-12)
			{
				// Rank-one patches still carry axial strain (important for a one-cell-wide connection).
				du = dx[i] / (float)(xx[i] + yy[i]);
				dv = dy[i] / (float)(xx[i] + yy[i]);
			}
			var a = du.Cross(nodes[i].Center);
			var b = dv.Cross(nodes[i].Center);
			stress[i] = new(u[i], v[i], a.Dot(u[i]), b.Dot(v[i]), .5f * (a.Dot(v[i]) + b.Dot(u[i])));
		}
		return stress;

		void Add(int first, int second)
		{
			var offset = nodes[second].Center - nodes[first].Center;
			double x = offset.Dot(u[first]), y = offset.Dot(v[first]);
			double weight = 1 / Math.Max(1e-10, x * x + y * y);
			var change = response[second] - response[first];
			xx[first] += weight * x * x; xy[first] += weight * x * y; yy[first] += weight * y * y;
			dx[first] += change * (float)(weight * x); dy[first] += change * (float)(weight * y);
		}
	}
}
