using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace World.Logic;

/// <summary>Connected mechanical patches; boundary cells retain full resolution and disconnected plate pieces never share a node.</summary>
internal sealed class PlateMechanicalPartition
{
	internal int[] NodeOfCell { get; }
	internal double[] Areas { get; }
	internal Vector3[] Centers { get; }
	internal int[] Plates { get; }
	internal bool[] Boundary { get; }

	internal PlateMechanicalPartition(PlateMechanicalMesh mesh, IReadOnlyList<int> owners, CancellationToken cancellation)
	{
		NodeOfCell = new int[owners.Count]; Array.Fill(NodeOfCell, -1);
		var boundary = Boundary = new bool[owners.Count];
		foreach (var edge in mesh.Edges)
			if (owners[edge.First] != owners[edge.Second]) boundary[edge.First] = boundary[edge.Second] = true;
		var areas = new List<double>(); var centers = new List<Vector3>(); var plates = new List<int>();
		var queue = new Queue<int>();
		for (int start = 0; start < owners.Count; start++)
		{
			if ((start & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (NodeOfCell[start] >= 0) continue;
			int node = areas.Count; double area = 0; var center = Vector3.Zero;
			NodeOfCell[start] = node; queue.Enqueue(start);
			while (queue.TryDequeue(out int cell))
			{
				area += mesh.Area[cell]; center += mesh.Ball.CellDirs[cell] * (float)mesh.Area[cell];
				if (boundary[cell]) continue;
				foreach (int other in mesh.Ball.CellNeighbors[cell])
				{
					if (NodeOfCell[other] >= 0 || boundary[other] || owners[other] != owners[start]
						|| mesh.ParentCell[other] != mesh.ParentCell[start]) continue;
					NodeOfCell[other] = node; queue.Enqueue(other);
				}
			}
			areas.Add(area); centers.Add(center.Normalized()); plates.Add(owners[start]);
		}
		Areas = areas.ToArray(); Centers = centers.ToArray(); Plates = plates.ToArray();
	}
}
