using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;

namespace World.Logic;

/// <summary>Trace two fracture tips from a failed edge through tensile, damaged material to the plate boundary.</summary>
internal sealed class PlateRiftSeam
{
	internal sealed record Division(HashSet<int> ChildCells, Vector3 ParentResponse, Vector3 ChildResponse, double Score);
	readonly record struct Link(int Next, int Edge, double Cost);
	readonly PlateMechanicalMesh _mesh;
	readonly IReadOnlyList<int> _owners;
	readonly PlateStressSolver.Field _stress;
	readonly float[] _damage;
	readonly Dictionary<int, List<Link>> _links = new();
	readonly IReadOnlyList<int> _cells;
	readonly HashSet<int> _boundary;
	readonly CancellationToken _cancellation;
	readonly int _parent;

	internal PlateRiftSeam(PlateMechanicalMesh mesh, IReadOnlyList<int> owners,
		PlateStressSolver.Field stress, float[] damage, IReadOnlyList<int> cells, IReadOnlyList<int> internalEdges,
		CancellationToken cancellation)
	{
		_mesh = mesh; _owners = owners; _stress = stress; _damage = damage; _parent = owners[cells[0]]; _cancellation = cancellation;
		_cells = cells;
		var degree = new Dictionary<int, byte>();
		int visits = 0;
		foreach (int index in internalEdges)
		{
			if ((visits++ & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var edge = mesh.Edges[index];
			var corners = mesh.Corners(index);
			degree[corners.First] = (byte)(degree.GetValueOrDefault(corners.First) + 1);
			degree[corners.Second] = (byte)(degree.GetValueOrDefault(corners.Second) + 1);
			float damageValue = Math.Min(damage[edge.First], damage[edge.Second]);
			var normal = (mesh.Ball.CellDirs[edge.Second] - mesh.Ball.CellDirs[edge.First]).Normalized();
			float tension = .5f * (stress.Stresses[stress.NodeOfCell[edge.First]].Normal(normal)
				+ stress.Stresses[stress.NodeOfCell[edge.Second]].Normal(normal));
			double cost = damageValue < .25f || tension < -.1f * PlateMaterialFailure.YieldStrainPerRound
				? double.PositiveInfinity
				: edge.Length * (1 + 6 * (1 - damageValue) * (1 - damageValue))
					/ Math.Max(.2f, tension / PlateMaterialFailure.YieldStrainPerRound);
			if (!double.IsFinite(cost)) continue;
			Add(corners.First, corners.Second); Add(corners.Second, corners.First);
			void Add(int from, int to)
			{
				if (!_links.TryGetValue(from, out var links)) _links.Add(from, links = new List<Link>(3));
				links.Add(new(to, index, cost));
			}
		}
		_boundary = degree.Where(entry => entry.Value == 1).Select(entry => entry.Key).ToHashSet();
	}

	internal Division Find(int seedEdge)
	{
		var corners = _mesh.Corners(seedEdge);
		var a = Position(corners.First); var b = Position(corners.Second);
		var center = (a + b).Normalized();
		var along = (b - a).Normalized();
		var normal = along.Cross(center).Normalized();
		var first = Trace(corners.First, corners.Second, center, -along, normal);
		if (first == null) return null;
		var second = Trace(corners.Second, corners.First, center, along, normal);
		if (second == null) return null;
		var seam = new HashSet<int>(first);
		seam.UnionWith(second); seam.Add(seedEdge);
		if (seam.Count != first.Count + second.Count + 1) return null;
		return Divide(seam);
	}

	List<int> Trace(int start, int forbidden, Vector3 center, Vector3 along, Vector3 normal)
	{
		var distance = new Dictionary<int, double> { [start] = 0 };
		var incoming = new Dictionary<int, (int Previous, int Edge)>();
		var queue = new PriorityQueue<int, (double Cost, int Vertex)>();
		queue.Enqueue(start, (0, start));
		int visits = 0;
		while (queue.TryDequeue(out int vertex, out var priority))
		{
			if ((visits++ & 511) == 0) _cancellation.ThrowIfCancellationRequested();
			if (priority.Cost != distance[vertex]) continue;
			if (_boundary.Contains(vertex))
			{
				var path = new List<int>();
				for (int cursor = vertex; cursor != start; cursor = incoming[cursor].Previous) path.Add(incoming[cursor].Edge);
				return path;
			}
			foreach (var link in _links[vertex])
			{
				if (link.Next == forbidden || !double.IsFinite(link.Cost)) continue;
				var point = Position(link.Next);
				if ((point - center).Dot(along) <= 0) continue;
				double deviation = (point - center).Dot(normal) / .15;
				double cost = priority.Cost + link.Cost * (1 + deviation * deviation);
				if (distance.TryGetValue(link.Next, out double old) && old <= cost) continue;
				distance[link.Next] = cost; incoming[link.Next] = (vertex, link.Edge);
				queue.Enqueue(link.Next, (cost, link.Next));
			}
		}
		return null;
	}

	Division Divide(HashSet<int> seam)
	{
		var blocked = new HashSet<(int, int)>();
		foreach (int index in seam)
		{
			var edge = _mesh.Edges[index]; blocked.Add((edge.First, edge.Second));
		}
		var seed = _mesh.Edges[seam.Min()];
		var first = Flood(seed.First, blocked);
		if (first.Contains(seed.Second)) return null;
		var second = Flood(seed.Second, blocked);
		if (first.Count + second.Count != _cells.Count || Math.Min(first.Count, second.Count) < 6) return null;
		double minimumArea = 50_000 / Math.Pow(World.Utils.SphericalFbmNoise.WorldRadiusKm, 2);
		var (firstArea, firstResponse) = Response(first);
		var (secondArea, secondResponse) = Response(second);
		if (Math.Min(firstArea, secondArea) < minimumArea) return null;
		var relativeTurn = secondResponse - firstResponse;
		double opening = 0, closing = 0, score = 0, length = 0;
		foreach (int index in seam)
		{
			var edge = _mesh.Edges[index];
			if (first.Contains(edge.First) == first.Contains(edge.Second)) return null;
			var a = _mesh.Ball.CellDirs[edge.First]; var b = _mesh.Ball.CellDirs[edge.Second];
			var normal = (b - a).Normalized() * (first.Contains(edge.First) ? 1 : -1);
			float motion = relativeTurn.Cross((a + b).Normalized()).Dot(normal);
			opening += edge.Length * Math.Max(0, motion); closing += edge.Length * Math.Max(0, -motion);
			score += edge.Length * Math.Min(_damage[edge.First], _damage[edge.Second]); length += edge.Length;
		}
		if (opening <= 1e-10 || closing > .05 * opening) return null;
		var mean = (firstResponse * (float)firstArea + secondResponse * (float)secondArea) / (float)(firstArea + secondArea);
		return new(second, firstResponse - mean, secondResponse - mean, score / length);
	}

	HashSet<int> Flood(int start, HashSet<(int, int)> blocked)
	{
		var visited = new HashSet<int> { start };
		var queue = new Queue<int>(); queue.Enqueue(start);
		while (queue.TryDequeue(out int cell))
		{
			if ((visited.Count & 511) == 0) _cancellation.ThrowIfCancellationRequested();
			foreach (int neighbor in _mesh.Ball.CellNeighbors[cell])
			{
				if (_owners[neighbor] != _parent || blocked.Contains(cell < neighbor ? (cell, neighbor) : (neighbor, cell))) continue;
				if (visited.Add(neighbor)) queue.Enqueue(neighbor);
			}
		}
		return visited;
	}

	(double Area, Vector3 Turn) Response(HashSet<int> cells)
	{
		double area = 0; var response = Vector3.Zero;
		foreach (int cell in cells)
		{
			area += _mesh.Area[cell]; response += _stress.Response[_stress.NodeOfCell[cell]] * (float)_mesh.Area[cell];
		}
		return (area, response / (float)area);
	}
	Vector3 Position(int vertex) => _mesh.Ball.Vertices.Positions[vertex] / _mesh.Ball.Radius;
}
