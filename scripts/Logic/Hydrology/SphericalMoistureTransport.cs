using System;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>按季节风搬运有限水量，连续分配目的地足迹，再守恒回分至细格。</summary>
internal sealed class SphericalMoistureTransport
{
	const float ReachKm = 600;
	readonly Ball _ball;
	readonly CoarseLayer _coarse;
	readonly ConservativeSphericalTransfer _transfer;
	readonly int[][] _footprints;
	readonly double _radiusChord;
	readonly int _maximumFootprint;

	/// <summary>Wind-dependent geometry only; no water inventory or cross-round state.</summary>
	internal sealed class Plan
	{
		internal readonly SphericalMoistureTransport Owner;
		internal readonly int[] Targets;
		internal readonly double[] Weights, WeightSums;
		internal Plan(SphericalMoistureTransport owner, int[] targets, double[] weights = null, double[] sums = null)
		{ Owner = owner; Targets = targets; Weights = weights; WeightSums = sums; }
	}

	/// <summary>Owned by one water-cycle evaluation; reused only between its sequential monthly settlements.</summary>
	internal sealed class Workspace
	{
		internal readonly SphericalMoistureTransport Owner;
		internal readonly double[] Source, Destination;
		internal double[] Carried { get; }
		internal Workspace(SphericalMoistureTransport owner)
		{
			Owner = owner;
			Carried = new double[owner._ball.CellIds.Length];
			if (owner._coarse == null) return;
			Source = new double[owner._coarse.Count]; Destination = new double[owner._coarse.Count];
		}
	}

	internal SphericalMoistureTransport(Ball ball, double[] areas, CoarseLayer coarse)
	{
		_ball = ball;
		_coarse = coarse;
		if (coarse == null) return;
		_radiusChord = 1.5 * coarse.NeighborKm / SphericalFbmNoise.WorldRadiusKm;
		_transfer = new ConservativeSphericalTransfer(ball.CellDirs, areas, coarse.Dirs, coarse.Neighbors,
			coarse.CoarseOfCell, _radiusChord);
		_footprints = new int[coarse.Count][];
		for (int cell = 0; cell < coarse.Count; cell++)
			_footprints[cell] = ConservativeSphericalTransfer.Neighborhood(cell, coarse.Neighbors);
		_maximumFootprint = _footprints.Max(row => row.Length);
	}

	internal Workspace CreateWorkspace() => new(this);

	internal Plan[] PreparePlans(Vector3[][] winds, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		var plans = new Plan[winds.Length];
		if (_ball.CellIds.Length >= 20_000 && winds.Length > 1)
			Parallel.For(0, winds.Length, new ParallelOptions { CancellationToken = cancellation,
				MaxDegreeOfParallelism = Math.Min(4, System.Environment.ProcessorCount) },
				month => plans[month] = BuildPlan(winds[month], cancellation));
		else for (int month = 0; month < winds.Length; month++) plans[month] = BuildPlan(winds[month], cancellation);
		return plans;
	}

	Plan BuildPlan(Vector3[] wind, CancellationToken cancellation)
	{
		if (wind.Length != _ball.CellIds.Length) throw new ArgumentException("Wind and transport grid differ.", nameof(wind));
		if (_coarse == null)
		{
			var targets = new int[wind.Length];
			for (int cell = 0; cell < wind.Length; cell++)
			{
				if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
				Vector3 target = Advect(_ball.CellDirs[cell], wind[cell]);
				targets[cell] = BallGeoIndex.CellAt(_ball, target);
			}
			return new(this, targets);
		}
		Vector3[] velocity = _transfer.Average(wind);
		var parents = new int[velocity.Length];
		var weights = new double[velocity.Length * _maximumFootprint];
		var sums = new double[velocity.Length];
		for (int cell = 0; cell < velocity.Length; cell++)
		{
			if ((cell & 255) == 0) cancellation.ThrowIfCancellationRequested();
			if (velocity[cell].LengthSquared() < 1e-16f)
			{
				parents[cell] = -1;
				continue;
			}
			Vector3 target = Advect(_coarse.Dirs[cell], velocity[cell]);
			int parent = _coarse.CoarseOfCell[BallGeoIndex.CellAt(_ball, target)];
			parents[cell] = parent;
			double sum = 0;
			int[] neighbors = _footprints[parent];
			for (int i = 0; i < neighbors.Length; i++)
			{
				double weight = Weight(neighbors[i], target);
				weights[cell * _maximumFootprint + i] = weight;
				sum += weight;
			}
			if (!(sum > 0)) throw new InvalidOperationException("The moisture footprint does not cover its target.");
			sums[cell] = sum;
		}
		return new(this, parents, weights, sums);
	}

	internal void Move(Plan plan, double[] sky, int months, Workspace workspace, CancellationToken cancellation,
		float[] condensationWeights = null)
	{
		if (!ReferenceEquals(plan.Owner, this) || !ReferenceEquals(workspace.Owner, this)
			|| sky.Length != workspace.Carried.Length || months < 1 || ReferenceEquals(sky, workspace.Carried))
			throw new ArgumentException("Invalid moisture transport plan or workspace.");
		cancellation.ThrowIfCancellationRequested();
		if (_coarse == null)
		{
			if (condensationWeights != null) throw new ArgumentException("水汽权重需要球面回分网格");
			Array.Clear(workspace.Carried);
			for (int cell = 0; cell < sky.Length; cell++)
			{
				if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
				workspace.Carried[plan.Targets[cell]] += sky[cell] / months;
			}
			return;
		}
		_transfer.Aggregate(sky, workspace.Source, months);
		Array.Clear(workspace.Destination);
		for (int cell = 0; cell < workspace.Source.Length; cell++)
		{
			if ((cell & 255) == 0) cancellation.ThrowIfCancellationRequested();
			double volume = workspace.Source[cell];
			if (volume == 0) continue;
			int parent = plan.Targets[cell];
			if (parent < 0) { workspace.Destination[cell] += volume; continue; }
			int[] neighbors = _footprints[parent];
			for (int i = 0; i < neighbors.Length; i++)
				workspace.Destination[neighbors[i]] += volume * plan.Weights[cell * _maximumFootprint + i] / plan.WeightSums[cell];
		}
		if (condensationWeights == null)
			_transfer.Expand(workspace.Destination, workspace.Carried);
		else
			// 粗层输送已完成，可以复用来源缓冲存放各目的格的归一化系数。
			_transfer.ExpandWeighted(workspace.Destination, condensationWeights, workspace.Carried, workspace.Source);
	}

	double Weight(int cell, Vector3 target)
		=> _transfer.CoarseAreas[cell] * ConservativeSphericalTransfer.Kernel(
			target.DistanceTo(_coarse.Dirs[cell]) / _radiusChord);

	static Vector3 Advect(Vector3 center, Vector3 wind)
	{
		wind -= center * wind.Dot(center);
		float speed = wind.Length();
		if (speed < 1e-8f) return center;
		float angle = ReachKm / SphericalFbmNoise.WorldRadiusKm * Math.Min(1, speed * 4);
		return (center * MathF.Cos(angle) + wind / speed * MathF.Sin(angle)).Normalized();
	}
}
