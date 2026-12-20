using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using World.Data;
using World.H3Grid;
using World.Utils;
using World.Utils.H3;
using Vector3 = Godot.Vector3;

namespace World.Logic;

/// <summary>Pulls the rotated plate footprints back onto common samples of the destination sphere.</summary>
internal sealed class SculptingCoverage
{
	internal readonly record struct Opponent(int Plate, CrustType Crust);
	internal sealed record Collision(int Winner, CrustType Crust, Opponent[] Opponents, float Strength);
	internal readonly record struct Opening(int First, int Second, int FirstDistance, int SecondDistance, float Width);
	readonly record struct Footprint(uint Mask, uint Continental, int Center, int Land, int Ocean);
	readonly record struct Front(int Cell, int Reference, int Distance);
	readonly record struct CollisionSource(int Plate, int Cell, CrustType Crust);

	internal int[] Reference { get; }
	internal byte[] BareSamples { get; }
	internal Collision[] Collisions { get; }
	internal Opening?[] Openings { get; }
	internal float Spacing { get; }
	readonly Ball _ball;
	readonly IReadOnlyList<int> _owners;
	readonly SculptingMotionSampler _motion;

	SculptingCoverage(Ball ball, PlateMovementResult movement, CancellationToken cancellation, PlateCoverageMotion coverage)
	{
		var surface = movement.Source.Surface;
		var thermal = movement.Source.ModuleStates.Find<OceanThermalState>();
		int size = surface.CellCount;
		int plateCount = movement.Plates.Count;
		_ball = ball;
		_motion = new SculptingMotionSampler(ball, movement, coverage);
		_owners = surface.PlateOfCell;
		Spacing = (float)(SpatialScale.Of(ball).NeighborCenterKm / SphericalFbmNoise.WorldRadiusKm);
		Reference = new int[size];
		BareSamples = new byte[size];
		Collisions = new Collision[size];
		Openings = new Opening?[size];
		// 所有板块仍在累计亚格运动时，离散领地原位覆盖。连续岩柱和基底照常搬运。
		if (coverage != null && Array.TrueForAll(coverage.InverseSteps, step => ReferenceEquals(step, RotationD.Identity)))
		{
			cancellation.ThrowIfCancellationRequested();
			for (int cell = 0; cell < size; cell++) Reference[cell] = cell;
			return;
		}
		var depths = new int[size];
		var sameCrust = new bool[size];
		var sizes = new int[plateCount];
		var centers = new Vector3[plateCount];
		var caps = new float[plateCount];
		var frontier = new Queue<int>();
		for (int cell = 0; cell < size; cell++)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			int plate = surface.PlateOfCell[cell];
			sizes[plate]++;
			centers[plate] += ball.CellDirs[cell];
			depths[cell] = -1;
			sameCrust[cell] = true;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (surface.CrustTypes[neighbor] != surface.CrustTypes[cell]) sameCrust[cell] = false;
				if (surface.PlateOfCell[neighbor] == plate || depths[cell] == 0) continue;
				depths[cell] = 0;
				frontier.Enqueue(cell);
			}
		}
		while (frontier.TryDequeue(out int cell))
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (depths[neighbor] >= 0) continue;
				depths[neighbor] = depths[cell] + 1;
				frontier.Enqueue(neighbor);
			}

		for (int plate = 0; plate < plateCount; plate++) centers[plate] = centers[plate].Normalized();
		for (int cell = 0; cell < size; cell++)
		{
			int plate = surface.PlateOfCell[cell];
			caps[plate] = Math.Max(caps[plate], ball.CellDirs[cell].DistanceTo(centers[plate]));
		}
		var inverse = movement.InverseSurfaceMoves;
		for (int plate = 0; plate < plateCount; plate++)
		{
			var forward = RotationOps.Inverse(coverage?.InverseSteps[plate] ?? inverse[plate]);
			centers[plate] = Rotate(forward, centers[plate]);
			caps[plate] += 2.5f * Spacing;
			caps[plate] += (float)(movement.Deformation?.MaximumDeviationRad[plate] ?? 0);
			caps[plate] *= caps[plate];
		}
		var options = new ParallelOptions { CancellationToken = cancellation };
		var collisionSources = new CollisionSource[size][];
		Parallel.For(0, size, options, cell =>
		{
			Vector3 center = ball.CellDirs[cell];
			int[] neighbors = ball.CellNeighbors[cell];
			Span<Vector3> probes = stackalloc Vector3[7];
			int sampleCount = neighbors.Length + 1;
			bool probesReady = false;
			uint all = (1u << sampleCount) - 1;
			Span<Footprint> hits = stackalloc Footprint[plateCount];
			hits.Clear();
			uint covered = 0;
			int best = -1, bestScore = 0, hitCount = 0;
			for (int plate = 0; plate < plateCount; plate++)
			{
				if (sizes[plate] == 0 || center.DistanceSquaredTo(centers[plate]) > caps[plate]) continue;
				int back = CellAt(ball, _motion.Backtrack(plate, center));
				bool centerInside = surface.PlateOfCell[back] == plate;
				Footprint hit;
				if (centerInside && depths[back] != 0 && sameCrust[back])
				{
					bool land = surface.CrustTypes[back] == CrustType.Continental;
					hit = new Footprint(all, land ? all : 0, back, land ? back : -1, land ? -1 : back);
				}
				else
				{
					bool near = centerInside;
					foreach (int neighbor in ball.CellNeighbors[back]) near |= surface.PlateOfCell[neighbor] == plate;
					if (!near) continue;
					if (!probesReady)
					{
						for (int index = 0; index < neighbors.Length; index++)
							probes[index + 1] = center.Lerp(ball.CellDirs[neighbors[index]], .36f).Normalized();
						probesReady = true;
					}
					uint mask = 0, continental = 0;
					int reference = -1, land = -1, ocean = -1;
					for (int index = 0; index < sampleCount; index++)
					{
						int old = index == 0 ? back : CellAt(ball, _motion.Backtrack(plate, probes[index]));
						if (surface.PlateOfCell[old] != plate) continue;
						uint bit = 1u << index;
						mask |= bit;
						if (reference < 0) reference = old;
						if (surface.CrustTypes[old] == CrustType.Continental)
						{
							continental |= bit;
							if (land < 0) land = old;
						}
						else if (ocean < 0) ocean = old;
					}
					hit = new Footprint(mask, continental, reference, land, ocean);
				}
				if (hit.Mask == 0) continue;
				hitCount++;
				hits[plate] = hit;
				covered |= hit.Mask;
				int score = 2 * BitOperations.PopCount(hit.Mask) + (int)(hit.Mask & 1);
				if (score > bestScore) (best, bestScore) = (hit.Center, score);
			}
			Reference[cell] = best;
			BareSamples[cell] = (byte)BitOperations.PopCount(all & ~covered);
			if (hitCount < 2) return;

			int winner = -1;
			float winnerScore = float.NegativeInfinity;
			double winnerAge = double.PositiveInfinity;
			bool winnerContinental = false;
			for (int plate = 0; plate < plateCount; plate++)
			{
				var hit = hits[plate];
				if (hit.Mask == 0) continue;
				uint shared = 0;
				for (int other = 0; other < plateCount; other++)
					if (other != plate) shared |= Shared(hit, hits[other]);
				if (shared == 0) continue;
				bool continental = (hit.Continental & shared) != 0;
				int core = Math.Max(0, depths[hit.Center]);
				float score = core + .24f * BitOperations.PopCount(hit.Mask) + .35f * MathF.Log(1 + sizes[plate]);
				// 陆壳覆盖洋壳。两片洋壳重叠时优先保留年轻的一侧，同龄时按连续前沿解决。
				double age = continental ? -1 : thermal?.Columns[hit.Ocean].AgeMa ?? 0;
				if (age < winnerAge || age == winnerAge && score > winnerScore)
					(winner, winnerScore, winnerContinental, winnerAge) = (plate, score, continental, age);
			}
			if (winner < 0) return;
			var winning = hits[winner];
			var opponents = new List<Opponent>(2);
			float strength = 0;
			for (int plate = 0; plate < plateCount; plate++)
			{
				if (plate == winner) continue;
				var hit = hits[plate];
				uint shared = Shared(winning, hit);
				if (shared == 0) continue;
				bool land = (shared & hit.Continental) != 0;
				opponents.Add(new Opponent(plate, land ? CrustType.Continental : CrustType.Oceanic));
				int winnerSource = winnerContinental ? winning.Land : winning.Ocean;
				int loserSource = land ? hit.Land : hit.Ocean;
				strength = Math.Max(strength, ball.CellDirs[winnerSource].DistanceTo(ball.CellDirs[loserSource]) / Spacing);
			}
			if (opponents.Count == 0) return;
			Reference[cell] = winnerContinental ? winning.Land : winning.Ocean;
			Collisions[cell] = new Collision(winner, winnerContinental ? CrustType.Continental : CrustType.Oceanic,
				opponents.ToArray(), strength);
			// 三板交汇保留逐对实际重叠的判定，避免把互不重叠的候选记成碰撞。
			if (opponents.Count != 1) return;
			if (!winnerContinental && thermal != null
				&& thermal.Columns[hits[opponents[0].Plate].Ocean].AgeMa != winnerAge) return;
			var sources = new List<CollisionSource>(opponents.Count + 1)
			{
				new(winner, Reference[cell], Collisions[cell].Crust)
			};
			foreach (var opponent in opponents)
				sources.Add(new CollisionSource(opponent.Plate,
					opponent.Crust == CrustType.Continental ? hits[opponent.Plate].Land : hits[opponent.Plate].Ocean,
					opponent.Crust));
			collisionSources[cell] = sources.ToArray();
		});
		ResolveCollisionTerritories(collisionSources, cancellation);
		FindOpenings(ball, movement, cancellation);
	}

	// 从未重叠的领地向碰撞区推进，使同壳型双方在连续前沿相遇。
	// 逐格比较旧边界深度会把上一轮边界的凹凸复制成新的嵌套领地。
	void ResolveCollisionTerritories(CollisionSource[][] candidates, CancellationToken cancellation)
	{
		var assigned = new bool[Reference.Length];
		var distance = new double[Reference.Length];
		Array.Fill(distance, double.PositiveInfinity);
		var queue = new PriorityQueue<(int Cell, CollisionSource Source), (double Distance, int Plate, int Cell)>();
		for (int cell = 0; cell < Reference.Length; cell++)
		{
			if (candidates[cell] == null) continue;
			foreach (int neighbor in _ball.CellNeighbors[cell])
			{
				if (candidates[neighbor] != null || Reference[neighbor] < 0) continue;
				Offer(cell, _owners[Reference[neighbor]], _ball.CellDirs[cell].DistanceTo(_ball.CellDirs[neighbor]));
			}
		}
		while (queue.TryDequeue(out var front, out var priority))
		{
			cancellation.ThrowIfCancellationRequested();
			int cell = front.Cell;
			if (assigned[cell] || priority.Distance != distance[cell]) continue;
			assigned[cell] = true;
			var old = Collisions[cell];
			var opponents = new List<Opponent>(candidates[cell].Length - 1);
			foreach (var candidate in candidates[cell])
				if (candidate.Plate != front.Source.Plate) opponents.Add(new Opponent(candidate.Plate, candidate.Crust));
			Reference[cell] = front.Source.Cell;
			Collisions[cell] = new Collision(front.Source.Plate, front.Source.Crust, opponents.ToArray(), old.Strength);
			foreach (int neighbor in _ball.CellNeighbors[cell])
				Offer(neighbor, front.Source.Plate,
					priority.Distance + _ball.CellDirs[cell].DistanceTo(_ball.CellDirs[neighbor]));
		}

		void Offer(int cell, int plate, double cost)
		{
			if (assigned[cell] || candidates[cell] == null || cost >= distance[cell]) return;
			foreach (var source in candidates[cell])
			{
				if (source.Plate != plate || Collisions[cell].Crust == CrustType.Continental
					&& source.Crust != CrustType.Continental) continue;
				distance[cell] = cost;
				queue.Enqueue((cell, source), (cost, plate, cell));
				return;
			}
		}
	}

	internal static SculptingCoverage Build(Ball ball, PlateMovementResult movement, CancellationToken cancellation,
		PlateCoverageMotion coverage = null) => new(ball, movement, cancellation, coverage);

	internal (int Cell, Vector3 Direction) ProjectSource(int source)
	{
		Vector3 direction = _motion.ProjectSource(source);
		return (CellAt(_ball, direction), direction);
	}

	static uint Shared(Footprint first, Footprint second)
	{
		uint mask = first.Mask & second.Mask;
		return (mask & 1) != 0 || BitOperations.PopCount(mask) >= 2 ? mask : 0;
	}

	void FindOpenings(Ball ball, PlateMovementResult movement, CancellationToken cancellation)
	{
		var owners = movement.Source.Surface.PlateOfCell;
		var first = new Front[Reference.Length];
		var second = new Front[Reference.Length];
		var queue = new Queue<Front>();
		for (int cell = 0; cell < Reference.Length; cell++)
		{
			if (BareSamples[cell] == 0) continue;
			// Covered samples in a partially empty cell also count as shore.
			if (Reference[cell] >= 0) Visit(cell, Reference[cell], 1);
			foreach (int neighbor in ball.CellNeighbors[cell])
				if (Reference[neighbor] >= 0) Visit(cell, Reference[neighbor], 1);
		}
		while (queue.TryDequeue(out Front marker))
		{
			if ((marker.Cell & 255) == 0) cancellation.ThrowIfCancellationRequested();
			foreach (int neighbor in ball.CellNeighbors[marker.Cell])
				if (BareSamples[neighbor] > 0) Visit(neighbor, marker.Reference, marker.Distance + 1);
		}
		for (int cell = 0; cell < Reference.Length; cell++)
		{
			Front a = first[cell], b = second[cell];
			if (a.Distance == 0 || Collisions[cell] != null) continue;
			// 只有两侧都存在且法向确实分离时才是张开；单侧漏格留给相邻采样继承。
			if (b.Distance == 0) continue;
			var (left, leftDirection) = ProjectSource(a.Reference);
			var (right, rightDirection) = ProjectSource(b.Reference);
			float opening = left == right ? 0 : SculptingBoundaryMotion.NormalMotion(ball, left, right, owners[a.Reference],
				owners[b.Reference], _motion);
			if (opening <= .12f) continue;
			float width = Math.Max(Reference[cell] < 0 ? Math.Min(a.Distance, b.Distance) : 0,
				opening * leftDirection.DistanceTo(rightDirection) / Spacing);
			Openings[cell] = new Opening(a.Reference, b.Reference, a.Distance, b.Distance, width);
		}

		void Visit(int cell, int reference, int distance)
		{
			var marker = new Front(cell, reference, distance);
			if (first[cell].Distance == 0) first[cell] = marker;
			else if (second[cell].Distance == 0 && owners[first[cell].Reference] != owners[reference]) second[cell] = marker;
			else return;
			queue.Enqueue(marker);
		}
	}

	static int CellAt(Ball ball, Vector3 point)
		=> ball.CellIndexOf(H3.LatLngToCell(new LatLng(Math.Atan2(point.Y, Math.Sqrt(point.X * point.X + point.Z * point.Z)),
			Math.Atan2(point.Z, point.X)), ball.Res));

	static Vector3 Rotate(RotationD rotation, Vector3 point)
	{
		var (x, y, z) = RotationOps.Apply(rotation, point.X, point.Y, point.Z);
		return new Vector3((float)x, (float)y, (float)z);
	}
}
