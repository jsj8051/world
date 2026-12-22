using World.Data;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.H3Grid;
using World.Utils;

namespace World.Render;

/// <summary>固定一次请求的流场，双向积分并分配动画相位。只读寻格索引随球壳复用。</summary>
internal abstract class FlowLineBuilder
{
	protected const float StepCells = 0.4f;              // 积分步长 = 邻格中心距 × 此系数（res4 约 18.6 km）
	protected const float MaxHalfArcRad = 0.25f;         // 单向最大弧长（rad）：双向合计 ≤ 0.5 rad
	protected const float MinLineArcRad = 0.02f;         // 短于此弧长的线不画
	protected const int MaxTraceSteps = 260;
	protected const float MinTraceSpeed = 0.22f;         // 低于此流速视为无场（积分到边界）

	// 场与几何
	protected readonly ReadOnlyColumn<Vector3> CellDirs;
	protected Vector3[] SmoothDirs;
	protected float[] Speed;
	protected ReadOnlyColumn<bool> Land;
	protected readonly ReadOnlyColumn<ReadOnlyRow<int>> Neighbors;
	readonly float _radius;
	protected readonly float GridArc;
	readonly NearestCellIndex _nearestCells;
	readonly Random _rng = new(42);
	readonly int _halfSteps;
	protected FlowWorkspace Workspace { get; private set; }
	protected CancellationToken Cancellation { get; }

	protected abstract int SeedCount { get; }
	protected abstract float MinSpeedMul { get; }
	protected abstract float FilledSpeed { get; }
	protected abstract float MinSeedSpeed { get; }
	// 着色只捕获所需的读数。工作区的借用期覆盖最后一次打包。
	protected abstract Func<FlowPoint, FlowStyle> CaptureStyle();

	protected FlowLineBuilder(Ball ball, CancellationToken cancellation)
	{
		Cancellation = cancellation;
		cancellation.ThrowIfCancellationRequested();
		CellDirs = ball.CellDirs;
		Neighbors = ball.CellNeighbors;
		_radius = ball.Radius;
		GridArc = (float)(SpatialScale.Of(ball).NeighborCenterKm / PlanetGeometry.PhysicalRadiusKm);
		_nearestCells = ball.NearestCells;
		// 与积分使用相同的浮点累加，避免向上取整在弧长边界多走或少走一步。
		for (float arc = 0; arc < MaxHalfArcRad && _halfSteps < MaxTraceSteps; arc += GridArc * StepCells)
			_halfSteps++;
	}

	internal FlowMeshPlan TraceLines(FlowWorkspace workspace)
	{
		Cancellation.ThrowIfCancellationRequested();
		Workspace = workspace;
		workspace.PrepareField(CellDirs.Length);
		Speed = workspace.Speed;
		if (!PrepareField()) return null;
		var lines = SelectLines(BuildLines());
		return new FlowMeshPlan(lines, _radius, CaptureStyle());
	}

	protected abstract bool PrepareField();
	protected virtual List<FlowLine> SelectLines(List<FlowLine> lines) => lines;

	// 1. 方向场 / 速度场
	protected void BuildField(IReadOnlyList<Vector3> raw, IReadOnlyList<float> strength)
	{
		int n = CellDirs.Length;

		// 两遍 1 环均值：一遍只抹掉一格尺度的抖动，两遍才够让流线不沿格边抽搐。
		var source = raw;
		for (int pass = 0; pass < 2; pass++)
		{
			var target = pass == 0 ? Workspace.FirstPass : Workspace.Directions;
			const int blockSize = 2048;
			Parallel.For(0, (n + blockSize - 1) / blockSize, BackgroundParallelism.Options(Cancellation), block =>
			{
				int end = Math.Min(n, (block + 1) * blockSize);
				for (int i = block * blockSize; i < end; i++)
				{
					target[i] = default;
					if (IsLand(i) || source[i].LengthSquared() < 1e-9f) continue;

					var sum = source[i];
					int weight = 1;
					foreach (int nb in Neighbors[i])
					{
						if (source[nb].LengthSquared() < 1e-9f) continue;
						sum += source[nb];
						weight++;
					}
					var mean = sum / weight;
					mean -= CellDirs[i] * mean.Dot(CellDirs[i]);
					if (mean.LengthSquared() > 0.0036f) target[i] = mean.Normalized();
				}
			});
			source = target;
		}
		SmoothDirs = Workspace.Directions;

		var coherent = Workspace.Marks;
		for (int i = 0; i < n; i++) coherent[i] = SmoothDirs[i].LengthSquared() > 1e-9f;

		// 涡心 / 弱场区没有源方向：从邻居逐轮扩散出方向，只用来把流线导出去，不给流速。
		for (int pass = 1; pass <= 24; pass++)
		{
			bool changed = false;
			for (int i = 0; i < n; i++)
			{
				if ((i & 2047) == 0) Cancellation.ThrowIfCancellationRequested();
				if (IsLand(i) || SmoothDirs[i].LengthSquared() > 1e-9f) continue;

				var sum = Vector3.Zero;
				int count = 0;
				foreach (int nb in Neighbors[i])
					if (SmoothDirs[nb].LengthSquared() > 1e-9f) { sum += SmoothDirs[nb]; count++; }

				if (count < 2) continue;
				var mean = sum / count;
				mean -= CellDirs[i] * mean.Dot(CellDirs[i]);
				if (mean.LengthSquared() < 0.04f * count * count) continue;   // 邻居方向互相抵消 ⇒ 保持无方向

				SmoothDirs[i] = mean.Normalized();
				changed = true;
			}
			if (!changed) break;
		}

		float maxStrength = 1e-6f;
		if (strength != null) foreach (float s in strength) if (s > maxStrength) maxStrength = s;

		for (int i = 0; i < n; i++)
		{
			if (IsLand(i) || !coherent[i] || strength == null || strength[i] <= 1e-5f)
			{
				Speed[i] = FilledSpeed;
				continue;
			}
			float norm = Mathf.Clamp(strength[i] / maxStrength, 0f, 1f);
			Speed[i] = MinSpeedMul + (1f - MinSpeedMul) * norm;
		}
	}

	/// <summary>该点的方向 / 流速：最近格 + 1 环 cos⁴ 加权；相干性过低视为无场。</summary>
	bool TrySample(Vector3 p, ref int cell, out Vector3 dir, out float speed)
	{
		cell = _nearestCells.Refine(p, cell, GridArc * 1.5f);
		return TryBlend(p, cell, out dir, out speed);
	}

	bool TryBlend(Vector3 p, int cell, out Vector3 dir, out float speed)
	{
		dir = Vector3.Zero;
		speed = 0f;

		if (cell < 0 || IsLand(cell)) return false;

		var sum = Vector3.Zero;
		float weightSum = 0f;
		float speedSum = 0f;

		void Blend(int c)
		{
			var d = SmoothDirs[c];
			if (d.LengthSquared() < 1e-9f) return;
			float w = MathOps.CosFourthWeight(CellDirs[c], p);
			sum += d * w;
			speedSum += Speed[c] * w;
			weightSum += w;
		}

		Blend(cell);
		foreach (int nb in Neighbors[cell]) Blend(nb);

		if (!(weightSum > 1e-6f)) return false;
		speed = speedSum / weightSum;
		sum -= p * sum.Dot(p);
		if (sum.LengthSquared() < 0.0625f * weightSum * weightSum) return false;
		dir = sum.Normalized();
		return speed >= MinTraceSpeed;
	}

	// 3. 种子 / 流线积分
	List<int> BuildSeeds()
	{
		var seeds = new List<int>(SeedCount);
		var used = Workspace.Marks;
		Array.Clear(used);
		double golden = Math.PI * (3.0 - Math.Sqrt(5.0));

		for (int k = 0; k < SeedCount && seeds.Count < SeedCount; k++)
		{
			if ((k & 255) == 0) Cancellation.ThrowIfCancellationRequested();
			float y = 1f - 2f * ((k + 0.5f) / SeedCount);
			float radius = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y));
			float phi = (float)(k * golden);
			var p = new Vector3(Mathf.Cos(phi) * radius, y, Mathf.Sin(phi) * radius);

			// 抖动小于半格：打散 Fibonacci 的规则感，又不把种子推进邻格。
			p = (p + RandomTangent(p, 0.35f * GridArc)).Normalized();
			int cell = NearestSeedCell(p);
			if (cell < 0 || used[cell]) continue;

			used[cell] = true;
			seeds.Add(cell);
		}
		return seeds;
	}

	Vector3 RandomTangent(Vector3 p, float scale)
	{
		var axis = Mathf.Abs(p.Y) < 0.9f ? Vector3.Up : Vector3.Right;
		var t1 = p.Cross(axis).Normalized();
		var t2 = p.Cross(t1).Normalized();
		float angle = (float)_rng.NextDouble() * Mathf.Tau;
		return (t1 * Mathf.Cos(angle) + t2 * Mathf.Sin(angle)) * scale;
	}

	/// <summary>种子吸附：最近格不可用时取 1 环内最近的可撒点格；无可用格返回 −1。</summary>
	int NearestSeedCell(Vector3 p)
	{
		int cell = _nearestCells.Nearest(p);
		if (cell < 0) return -1;
		if (IsSeedable(cell)) return cell;

		int best = -1;
		float bestDistance = float.MaxValue;
		foreach (int nb in Neighbors[cell])
		{
			if (!IsSeedable(nb)) continue;
			float distance = (CellDirs[nb] - p).LengthSquared();
			if (distance < bestDistance) { bestDistance = distance; best = nb; }
		}
		return best;
	}

	bool IsLand(int cell) => Land != null && Land[cell];

	bool IsSeedable(int cell) =>
		!IsLand(cell) && SmoothDirs[cell].LengthSquared() > 1e-9f && Speed[cell] >= MinSeedSpeed;

	List<FlowLine> BuildLines()
	{
		var seeds = BuildSeeds();
		var traced = new FlowLine[seeds.Count];
		Workspace.ReservePaths(Math.Min(SeedCount, CellDirs.Length));
		Parallel.For(0, seeds.Count, BackgroundParallelism.Options(Cancellation),
			i => traced[i] = TraceSeed(seeds[i], Workspace.Path(i, 2 * _halfSteps + 1)));

		// 采样和动画相位都按种子原序消耗随机数，结果与线程完成顺序无关。
		var lines = new List<FlowLine>(seeds.Count);
		foreach (var line in traced)
		{
			if (line == null) continue;
			line.Phase = (float)_rng.NextDouble();
			lines.Add(line);
		}
		return lines;
	}

	// 种子放在工作区中央。逆向往左写，正向往右写，两侧共用起点。
	FlowLine TraceSeed(int seed, FlowPoint[] buffer)
	{
		int cell = seed;
		var start = CellDirs[seed];
		if (!TrySample(start, ref cell, out var initialDirection, out _)) return null;
		buffer[_halfSteps] = new FlowPoint(start, seed, Speed[seed]);
		int last = Trace(buffer, initialDirection, 1);
		int first = Trace(buffer, initialDirection, -1);
		int count = last - first + 1;
		if (count < 5) return null;

		float arc = 0f;
		for (int i = first + 1; i <= last; i++)
			arc += (buffer[i].Position - buffer[i - 1].Position).Length();
		if (arc < MinLineArcRad) return null;
		return new FlowLine(buffer.AsMemory(first, count)) { ArcRadians = arc };
	}

	/// <summary>球面 RK4 积分，返回最后写入的位置。终点采样同时提供下一步的起始方向。</summary>
	int Trace(FlowPoint[] buffer, Vector3 direction, int sign)
	{
		int cursor = _halfSteps;
		int cell = buffer[cursor].Cell;
		var start = buffer[cursor].Position;
		var p = start;
		float arc = 0f;
		float stepLength = GridArc * StepCells;
		float halfStep = stepLength * 0.5f;

		for (int step = 0; step < _halfSteps; step++)
		{
			var k1 = direction * sign;
			if (!TrySample((p + k1 * halfStep).Normalized(), ref cell, out var k2, out _)) break;
			k2 *= sign;
			if (!TrySample((p + k2 * halfStep).Normalized(), ref cell, out var k3, out _)) break;
			k3 *= sign;
			if (!TrySample((p + k3 * stepLength).Normalized(), ref cell, out var k4, out _)) break;
			k4 *= sign;

			var tangent = (k1 + 2f * k2 + 2f * k3 + k4) / 6f;
			var next = (p + tangent * stepLength).Normalized();
			if (!TrySample(next, ref cell, out direction, out var speed)) break;
			arc += stepLength;
			cursor += sign;
			buffer[cursor] = new FlowPoint(next, cell, speed);
			p = next;
			if (step >= 2 && arc > 0.05f && next.Dot(start) > 0.99995f) break;

			// 与逐步重新寻格保持一致。仅当再次细化落入另一格时重算邻域混合。
			int refined = _nearestCells.Refine(p, cell, GridArc * 1.5f);
			if (refined == cell) continue;
			cell = refined;
			if (!TryBlend(p, cell, out direction, out _)) break;
		}
		return cursor;
	}
}
