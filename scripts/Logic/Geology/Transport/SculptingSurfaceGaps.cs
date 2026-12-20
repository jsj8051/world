using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>把真实张开的空缺接回两侧地表：距离场用真实弦长，缺口高度由边界固定扩散得到。</summary>
internal static class SculptingSurfaceGaps
{
	const int HeightSmoothPasses = 160;

	internal sealed record Columns(int[] Owners, float[] Heights, CrustType[] CrustTypes, int[] ProvinceIds)
	{
		internal Columns(int count) : this(new int[count], new float[count], new CrustType[count], new int[count]) { }
	}

	internal static bool[] Classify(Ball ball, Columns surface, SculptingCoverage coverage, IReadOnlyList<int> sampledCells,
		SculptingSurfaceState previous, SculptingCrustContact[] contacts, float oceanDepth, CancellationToken cancellation)
	{
		float sea = previous.SeaLevelM;
		float drowned = sea - .25f * oceanDepth;
		var survives = new bool[previous.SampledPlateOrientations.Count];
		int[] remainingShore = null;
		foreach (int source in sampledCells)
			if (source >= 0) survives[previous.PlateOfCell[source]] = true;
		var gap = new bool[surface.Owners.Length];
		for (int cell = 0; cell < surface.Owners.Length; cell++)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (sampledCells[cell] < 0) gap[cell] = true;
			else continue;
			var opening = coverage.Openings[cell].Value;
			int first = opening.First, second = opening.Second;
			if (!survives[previous.PlateOfCell[first]])
			{
				if (survives[previous.PlateOfCell[second]])
				{
					(first, second) = (second, first);
				}
				else
				{
					remainingShore ??= SculptingSurfaceSampling.ExtendShore(ball, sampledCells, cancellation);
					first = remainingShore[cell];
				}
			}
			float firstHeight = previous.HeightM[first], secondHeight = previous.HeightM[second];
			bool marine = previous.CrustTypes[first] == CrustType.Oceanic
				|| previous.CrustTypes[opening.First] == CrustType.Oceanic
				|| previous.CrustTypes[opening.Second] == CrustType.Oceanic
				|| opening.Width >= 2 && firstHeight <= drowned && secondHeight <= drowned;
			surface.Owners[cell] = previous.PlateOfCell[first];
			surface.CrustTypes[cell] = marine ? CrustType.Oceanic : CrustType.Continental;
			surface.ProvinceIds[cell] = marine ? -1 : previous.CrustProvinceIds[first];
			contacts[cell] = marine ? SculptingCrustContact.OceanSpreading : SculptingCrustContact.ContinentalStretch;
		}
		return gap;
	}

	// 距离场用真实弦长，扩散解把两岸高度抹平；深度剖面按到岸的连续距离推进，不再有跳距台阶。
	internal static void FillHeights(Ball ball, Columns surface, bool[] gap, SculptingCoverage coverage,
		SculptingSurfaceState previous, float oceanDepth, CancellationToken cancellation)
	{
		int count = surface.Heights.Length;
		cancellation.ThrowIfCancellationRequested();
		var openings = new List<int>();
		for (int cell = 0; cell < count; cell++)
			if (gap[cell]) openings.Add(cell);
		if (openings.Count == 0) return;
		float sea = previous.SeaLevelM;
		float waterline = sea - MathF.Min(20f, .10f * oceanDepth);
		float target = sea - oceanDepth;
		var distance = new float[count];
		Array.Fill(distance, float.PositiveInfinity);
		var frontier = new PriorityQueue<int, float>();
		foreach (int cell in openings)
		{
			foreach (int neighbor in ball.CellNeighbors[cell])
				if (!gap[neighbor]) distance[cell] = Math.Min(distance[cell], ChordKm(ball, cell, neighbor));
			if (!float.IsFinite(distance[cell]))
			{
				var opening = coverage.Openings[cell].Value;
				distance[cell] = Math.Max(1, ChordKm(ball, cell, opening.First));
				surface.Heights[cell] = previous.BaseHeightM[opening.First];
			}
			else
			{
				surface.Heights[cell] = BoundaryMean(ball, gap, surface, cell);
				if (surface.CrustTypes[cell] == CrustType.Oceanic)
					surface.Heights[cell] = MathF.Min(surface.Heights[cell], waterline);
			}
			frontier.Enqueue(cell, distance[cell]);
		}
		while (frontier.TryDequeue(out int cell, out float current))
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (current > distance[cell]) continue;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (!gap[neighbor]) continue;
				float candidate = current + ChordKm(ball, cell, neighbor);
				if (candidate >= distance[neighbor]) continue;
				distance[neighbor] = candidate;
				frontier.Enqueue(neighbor, candidate);
			}
		}

		var component = new int[count];
		Array.Fill(component, -1);
		var componentMax = new List<float>();
		var queue = new Queue<int>();
		foreach (int seed in openings)
		{
			if (component[seed] >= 0) continue;
			int id = componentMax.Count;
			float maximum = 0;
			component[seed] = id;
			queue.Enqueue(seed);
			while (queue.TryDequeue(out int cell))
			{
				maximum = Math.Max(maximum, distance[cell]);
				foreach (int neighbor in ball.CellNeighbors[cell])
				{
					if (!gap[neighbor] || component[neighbor] >= 0) continue;
					component[neighbor] = id;
					queue.Enqueue(neighbor);
				}
			}
			componentMax.Add(Math.Max(maximum, 1e-3f));
		}

		for (int pass = 0; pass < HeightSmoothPasses; pass++)
		{
			cancellation.ThrowIfCancellationRequested();
			foreach (int cell in openings)
			{
				if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
				bool marine = surface.CrustTypes[cell] == CrustType.Oceanic;
				double sum = 0;
				int neighbors = 0;
				foreach (int neighbor in ball.CellNeighbors[cell])
				{
					sum += marine ? MathF.Min(surface.Heights[neighbor], waterline) : surface.Heights[neighbor];
					neighbors++;
				}
				if (neighbors > 0) surface.Heights[cell] = (float)(sum / neighbors);
			}
		}

		foreach (int cell in openings)
		{
			if (surface.CrustTypes[cell] != CrustType.Oceanic) continue;
			float position = distance[cell] / componentMax[component[cell]];
			float weight = MathOps.Smoothstep(0, 1, position);
			// 扩散可能把远处深水带到浅岸。接岸处只在本地岸高和洋脊之间插值。
			float low = target, high = target;
			bool touchesShore = false;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (gap[neighbor]) continue;
				touchesShore = true;
				float shore = Math.Min(surface.Heights[neighbor], waterline);
				low = Math.Min(low, shore);
				high = Math.Max(high, shore);
			}
			float start = touchesShore ? Math.Clamp(surface.Heights[cell], low, high) : surface.Heights[cell];
			surface.Heights[cell] = start + weight * (target - start);
		}
	}

	static float BoundaryMean(Ball ball, bool[] gap, Columns surface, int cell)
	{
		double sum = 0;
		int count = 0;
		foreach (int neighbor in ball.CellNeighbors[cell])
		{
			if (gap[neighbor]) continue;
			sum += surface.Heights[neighbor];
			count++;
		}
		return count == 0 ? surface.Heights[cell] : (float)(sum / count);
	}

	static float ChordKm(Ball ball, int first, int second)
		=> ball.CellDirs[first].DistanceTo(ball.CellDirs[second]) * (float)SphericalFbmNoise.WorldRadiusKm;
}
