using System;
using System.Collections.Generic;
using System.Threading;

namespace World.Logic;

/// <summary>Budgeted fracture proposals from locally failed material, regardless of total plate area.</summary>
internal sealed class PlateRift(PlateMechanicalMesh mesh)
{
	internal sealed record Proposal(int ParentId, PlateRiftSeam.Division Division);
	internal Proposal Find(IReadOnlyList<int> owners, PlateStressSolver.Field stress, float[] damage, CancellationToken cancellation)
	{
		if (!stress.Converged) return null;
		var candidates = new Dictionary<int, PriorityQueue<int, (double Score, int Edge)>>();
		for (int index = 0; index < mesh.Edges.Length; index++)
		{
			if ((index & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var edge = mesh.Edges[index];
			if (owners[edge.First] != owners[edge.Second]) continue;
			float failed = Math.Min(damage[edge.First], damage[edge.Second]);
			if (failed < PlateMaterialFailure.FailureDamage) continue;
			var normal = (mesh.Ball.CellDirs[edge.Second] - mesh.Ball.CellDirs[edge.First]).Normalized();
			float tension = .5f * (stress.Stresses[stress.NodeOfCell[edge.First]].Normal(normal)
				+ stress.Stresses[stress.NodeOfCell[edge.Second]].Normal(normal));
			if (tension < .25f * PlateMaterialFailure.YieldStrainPerRound) continue;
			int parent = owners[edge.First];
			if (!candidates.TryGetValue(parent, out var queue)) candidates.Add(parent, queue = new());
			queue.Enqueue(index, (failed * tension, -index));
			if (queue.Count > 64) queue.Dequeue();
		}
		var ranked = new List<int>();
		if (candidates.Count == 0) return null;
		var depth = InteriorDepth(owners, candidates, cancellation);
		var interior = new Dictionary<int, PriorityQueue<int, (double Score, int Edge)>>();
		for (int index = 0; index < mesh.Edges.Length; index++)
		{
			if ((index & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var edge = mesh.Edges[index]; int parent = owners[edge.First];
			if (parent != owners[edge.Second] || !candidates.ContainsKey(parent)
				|| Math.Min(damage[edge.First], damage[edge.Second]) < PlateMaterialFailure.FailureDamage) continue;
			var normal = (mesh.Ball.CellDirs[edge.Second] - mesh.Ball.CellDirs[edge.First]).Normalized();
			float tension = .5f * (stress.Stresses[stress.NodeOfCell[edge.First]].Normal(normal)
				+ stress.Stresses[stress.NodeOfCell[edge.Second]].Normal(normal));
			if (tension <= .25f * PlateMaterialFailure.YieldStrainPerRound) continue;
			if (!interior.TryGetValue(parent, out var queue)) interior.Add(parent, queue = new());
			queue.Enqueue(index, (Math.Min(depth[edge.First], depth[edge.Second]), -index));
			if (queue.Count > 8) queue.Dequeue();
		}
		var plateCandidates = new List<(int Plate, List<int> Edges, double Score)>();
		foreach (var item in candidates)
		{
			var edges = new List<int>(); double peak = 0;
			while (item.Value.TryDequeue(out int edge, out var priority)) { edges.Add(edge); peak = priority.Score; }
			edges.Reverse();
			if (interior.TryGetValue(item.Key, out var inner))
			{
				var inside = new List<int>(); while (inner.TryDequeue(out int index, out _)) inside.Add(index);
				inside.Reverse(); edges.InsertRange(Math.Min(1, edges.Count), inside);
			}
			plateCandidates.Add((item.Key, edges, peak));
		}
		plateCandidates.Sort((a,b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Plate.CompareTo(b.Plate));
		// Round-robin by plate prevents one heavily loaded boundary from consuming every candidate slot.
		for (int rank = 0; rank < 64; rank++)
			foreach (var item in plateCandidates) if (rank < item.Edges.Count) ranked.Add(item.Edges[rank]);
		var planners = new Dictionary<int, PlateRiftSeam>();
		var internalEdges = new Dictionary<int, List<int>>();
		var cells = new Dictionary<int, List<int>>();
		foreach (int parent in candidates.Keys) { internalEdges.Add(parent, new()); cells.Add(parent, new()); }
		for (int cell = 0; cell < owners.Count; cell++) if (cells.TryGetValue(owners[cell], out var list)) list.Add(cell);
		for (int index = 0; index < mesh.Edges.Length; index++)
		{
			var edge = mesh.Edges[index];
			if (owners[edge.First] == owners[edge.Second] && internalEdges.TryGetValue(owners[edge.First], out var list)) list.Add(index);
		}
		var selected = new List<int>();
		foreach (int index in ranked)
		{
			var edge = mesh.Edges[index];
			bool nearby = false;
			foreach (int previous in selected)
				if (owners[mesh.Edges[previous].First] == owners[edge.First]
					&& mesh.Ball.CellDirs[mesh.Edges[previous].First].DistanceTo(mesh.Ball.CellDirs[edge.First]) < .1f) { nearby = true; break; }
			if (nearby) continue;
			selected.Add(index);
			int parent = owners[edge.First];
			if (!planners.TryGetValue(parent, out var planner))
				planners.Add(parent, planner = new PlateRiftSeam(mesh, owners, stress, damage, cells[parent], internalEdges[parent], cancellation));
			var division = planner.Find(index);
			if (division != null) return new(parent, division);
			if (selected.Count == 24) break;
		}
		return null;
	}

	int[] InteriorDepth(IReadOnlyList<int> owners, Dictionary<int, PriorityQueue<int, (double Score, int Edge)>> candidates,
		CancellationToken cancellation)
	{
		var depth = new int[owners.Count]; Array.Fill(depth, -1);
		var queue = new Queue<int>();
		foreach (var edge in mesh.Edges)
		{
			if (owners[edge.First] == owners[edge.Second]) continue;
			Seed(edge.First); Seed(edge.Second);
		}
		while (queue.TryDequeue(out int cell))
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			foreach (int neighbor in mesh.Ball.CellNeighbors[cell])
			{
				if (owners[neighbor] != owners[cell] || depth[neighbor] >= 0) continue;
				depth[neighbor] = depth[cell] + 1; queue.Enqueue(neighbor);
			}
		}
		return depth;
		void Seed(int cell)
		{
			if (depth[cell] >= 0 || !candidates.ContainsKey(owners[cell])) return;
			depth[cell] = 0; queue.Enqueue(cell);
		}
	}
}
