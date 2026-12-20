using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>Keep resolved detached fragments as plates; accrete only fragments below the spatial resolution.</summary>
internal static class PlateFragmentAccretion
{
	internal static void Apply(Ball ball, int[] owners, List<SculptingPlateState> plates,
		IReadOnlyList<PlateRotation> rotations, CancellationToken cancellation)
	{
		int plateCount = plates.Count;
		var componentOf = new int[owners.Length];
		Array.Fill(componentOf, -1);
		var largest = new int[plateCount];
		Array.Fill(largest, -1);
		var sizes = new List<int>();
		var centers = new List<Vector3>();
		var areas = new List<double>();
		var componentOwners = new List<int>();
		var search = new Queue<int>();
		for (int start = 0; start < owners.Length; start++)
		{
			if (componentOf[start] >= 0) continue;
			int component = sizes.Count;
			int owner = owners[start];
			int size = 0;
			var center = Vector3.Zero;
			double area = 0;
			componentOf[start] = component;
			search.Enqueue(start);
			while (search.TryDequeue(out int cell))
			{
				if ((size & 1023) == 0) cancellation.ThrowIfCancellationRequested();
				size++;
				center += ball.CellDirs[cell];
				foreach (int neighbor in ball.CellNeighbors[cell])
				{
					if (componentOf[neighbor] >= 0 || owners[neighbor] != owner) continue;
					componentOf[neighbor] = component;
					search.Enqueue(neighbor);
				}
			}
			sizes.Add(size);
			centers.Add(center); areas.Add(area); componentOwners.Add(owner);
			if (largest[owner] < 0 || size > sizes[largest[owner]]) largest[owner] = component;
		}

		// Most plates remain connected. Measure exact area only for secondary components,
		// stopping once their eligibility is known; avoid a native area call for every world cell each round.
		for (int cell = 0; cell < owners.Length; cell++)
		{
			int component = componentOf[cell];
			if (component != largest[owners[cell]] && sizes[component] >= 6 && areas[component] < 50_000)
				areas[component] += SpatialScale.ExactCellAreaKm2(ball.CellIds[cell]);
		}
		var resolved = new bool[sizes.Count];
		for (int component = 0; component < sizes.Count; component++)
		{
			int owner = componentOwners[component];
			resolved[component] = component == largest[owner];
			if (resolved[component] || sizes[component] < 6 || areas[component] < 50_000) continue;
			var parent = plates[owner];
			int child = plates.Count;
			var seed = PlateFragmentMotion.ReferenceSeed(centers[component], parent);
			var rotation = parent.RotationOverride ?? rotations[owner];
			plates.Add(new SculptingPlateState(child, parent.Density, seed, parent.Orientation)
				.WithFragmentMotion(seed, new PlateRotation(child, rotation.Axis, rotation.AngleRadians)));
			componentOwners[component] = child;
			resolved[component] = true;
		}
		var settled = new bool[owners.Length];
		var frontier = new PriorityQueue<(int Cell, int Owner), (double Distance, int Owner, int Cell)>();
		for (int cell = 0; cell < owners.Length; cell++)
		{
			settled[cell] = resolved[componentOf[cell]];
			if (settled[cell]) owners[cell] = componentOwners[componentOf[cell]];
		}
		for (int cell = 0; cell < owners.Length; cell++)
		{
			if (!settled[cell]) continue;
			foreach (int neighbor in ball.CellNeighbors[cell])
				if (!settled[neighbor]) frontier.Enqueue((neighbor, owners[cell]),
					(ball.CellDirs[cell].DistanceTo(ball.CellDirs[neighbor]), owners[cell], neighbor));
		}
		while (frontier.TryDequeue(out var front, out var priority))
		{
			cancellation.ThrowIfCancellationRequested();
			int cell = front.Cell;
			if (settled[cell]) continue;
			settled[cell] = true;
			owners[cell] = front.Owner;
			foreach (int neighbor in ball.CellNeighbors[cell])
				if (!settled[neighbor]) frontier.Enqueue((neighbor, front.Owner),
					(priority.Distance + ball.CellDirs[cell].DistanceTo(ball.CellDirs[neighbor]), front.Owner, neighbor));
		}
	}
}
