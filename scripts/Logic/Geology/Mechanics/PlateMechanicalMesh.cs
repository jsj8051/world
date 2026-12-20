using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Godot;
using World.H3Grid;
using World.Utils;
using H3 = World.Utils.H3.H3;

namespace World.Logic;

/// <summary>同一球网共享几何，边角按需计算。板块归属、受力和损伤不进入几何缓存。</summary>
internal sealed class PlateMechanicalMesh
{
	internal const int InteriorResolution = 2;
	internal readonly record struct Edge(int First, int Second, float Distance, float Length);
	internal Ball Ball { get; }
	internal Edge[] Edges { get; }
	internal int[] ParentCell { get; }
	internal double[] Area { get; }
	readonly int[] _firstVertex, _secondVertex;
	readonly ulong[][] _cellCorners;
	static readonly ConditionalWeakTable<Ball, PlateMechanicalMesh> Geometry = new();

	internal static PlateMechanicalMesh For(Ball ball, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		return Geometry.GetValue(ball, grid => new PlateMechanicalMesh(grid, cancellation));
	}

	internal PlateMechanicalMesh(Ball ball, CancellationToken cancellation = default)
	{
		Ball = ball;
		int count = ball.CellIds.Length;
		ParentCell = new int[count];
		Area = new double[count];
		_cellCorners = new ulong[count][];
		var parents = new Dictionary<ulong, int>();
		var edges = new List<Edge>(3 * count);
		double radius = SphericalFbmNoise.WorldRadiusKm;
		var cellAreas = ball.ExactCellAreasKm2;
		for (int cell = 0; cell < count; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			ulong parent = H3.CellToParent(ball.CellIds[cell], Math.Min(InteriorResolution, ball.Res));
			if (!parents.TryGetValue(parent, out int index)) parents.Add(parent, index = parents.Count);
			ParentCell[cell] = index;
			Area[cell] = cellAreas[cell] / (radius * radius);
		}
		for (int cell = 0; cell < count; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (neighbor <= cell) continue;
				float distance = ball.CellDirs[cell].DistanceTo(ball.CellDirs[neighbor]);
				// Finite-volume face length from the two adjacent cell areas, in unit-sphere coordinates.
				float length = (float)((Area[cell] + Area[neighbor]) / (3 * distance));
				edges.Add(new(cell, neighbor, distance, length));
			}
		}
		Edges = edges.ToArray();
		_firstVertex = new int[Edges.Length]; _secondVertex = new int[Edges.Length];
	}

	internal (int First, int Second) Corners(int edgeIndex)
	{
		int cached = Volatile.Read(ref _firstVertex[edgeIndex]);
		if (cached != 0) return (cached - 1, _secondVertex[edgeIndex]);
		var edge = Edges[edgeIndex];
		var first = CellCorners(edge.First);
		var second = CellCorners(edge.Second);
		int left = -1, right = -1;
		foreach (ulong vertex in first)
		{
			if (Array.IndexOf(second, vertex) < 0) continue;
			if (left < 0) left = Ball.VertexIndexOf(vertex);
			else right = Ball.VertexIndexOf(vertex);
		}
		if (right < 0) throw new InvalidOperationException("Adjacent cells must share an edge.");
		_secondVertex[edgeIndex] = right;
		Volatile.Write(ref _firstVertex[edgeIndex], left + 1);
		return (left, right);
	}

	ulong[] CellCorners(int cell)
	{
		var corners = Volatile.Read(ref _cellCorners[cell]);
		if (corners != null) return corners;
		corners = H3.CellToVertexes(Ball.CellIds[cell]);
		return Interlocked.CompareExchange(ref _cellCorners[cell], corners, null) ?? corners;
	}
}
