using System;
using System.Linq;
using Godot;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class MoistureTransportTests
{
	internal static void UniformWaterStaysUniformAndConserved()
	{
		var ball = new Ball(3, 2);
		var coarse = CoarseLayer.Parent(ball, 2);
		double[] areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var transfer = new ConservativeSphericalTransfer(ball.CellDirs, areas, coarse.Dirs, coarse.Neighbors,
			coarse.CoarseOfCell, 1.5 * coarse.NeighborKm / SphericalFbmNoise.WorldRadiusKm);
		var uniform = areas.Select(area => area * 25 / 1e6).ToArray();
		var aggregated = new double[coarse.Count];
		var restored = new double[areas.Length];
		transfer.Aggregate(uniform, aggregated); transfer.Expand(aggregated, restored);
		Program.True(restored.Select((value, i) => Math.Abs(value / uniform[i] - 1)).Max() < 1e-12,
			"均匀柱状水量经过粗细网格转换后保持均匀");
		var localized = new double[areas.Length];
		localized[100] = 7;
		var expanded = new double[areas.Length];
		transfer.Aggregate(localized, aggregated); transfer.Expand(aggregated, expanded);
		Program.Near(expanded.Sum(), 7, 1e-11, "局部水量回分保持总量");
		Program.True(expanded.All(v => v >= 0), "连续回分不得产生负水量");

		var transport = new SphericalMoistureTransport(ball, areas, coarse);
		var work = transport.CreateWorkspace();
		var plans = transport.PreparePlans(new[] { new Vector3[areas.Length], ball.CellDirs.Select(p => p.Cross(Vector3.Up) * .1f).ToArray() }, default);
		transport.Move(plans[0], uniform, 1, work, default);
		Program.True(work.Carried.Select((value, i) => Math.Abs(value / uniform[i] - 1)).Max() < 1e-12,
			"无风的均匀水汽场不会长出父格花纹");

		// 纬圈上的平移不改变面积密度，应维持近似均匀，不能形成父格棋盘。
		transport.Move(plans[1], uniform, 1, work, default);
		var moved = work.Carried;
		Program.Near(moved.Sum() / uniform.Sum(), 1, 1e-11, "风输送保持整体水量");
		double rms = Math.Sqrt(moved.Select((value, i) => Math.Pow(value / uniform[i] - 1, 2)).Average());
		Console.WriteLine($"  均匀纬圈输水的密度偏差 RMS {rms:P2}");
		Program.True(rms < .05, "均匀纬圈输水的网格误差应低于 5%");
	}

	internal static void ReconstructedFieldVariesInsideParentCells()
	{
		var ball = new Ball(3, 2);
		var coarse = CoarseLayer.Parent(ball, 2);
		double[] areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var transfer = new ConservativeSphericalTransfer(ball.CellDirs, areas, coarse.Dirs, coarse.Neighbors,
			coarse.CoarseOfCell, 1.5 * coarse.NeighborKm / SphericalFbmNoise.WorldRadiusKm);
		double[] field = coarse.Dirs.Select((dir, i) => transfer.CoarseAreas[i] * (1 + .5 * dir.X)).ToArray();
		var fine = new double[areas.Length]; transfer.Expand(field, fine);
		var minimum = Enumerable.Repeat(double.PositiveInfinity, coarse.Count).ToArray();
		var maximum = new double[coarse.Count];
		for (int cell = 0; cell < areas.Length; cell++)
		{
			int parent = coarse.CoarseOfCell[cell];
			double density = fine[cell] / areas[cell];
			minimum[parent] = Math.Min(minimum[parent], density);
			maximum[parent] = Math.Max(maximum[parent], density);
		}
		Program.True(minimum.Select((value, i) => maximum[i] - value).Count(v => v > .0001) > .99 * coarse.Count,
			"平滑场在父格内部连续变化，不得复制为单色大六边形");
		Program.Near(fine.Sum() / field.Sum(), 1, 1e-11, "跨父格的连续回分保持体积");
	}

	internal static void PreparedPlansAndReusableBuffersAreIsolated()
	{
		var ball = new Ball(3, 2);
		var coarse = CoarseLayer.Parent(ball, 2);
		double[] areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var transport = new SphericalMoistureTransport(ball, areas, coarse);
		var east = ball.CellDirs.Select(p => p.Cross(Vector3.Up) * .15f).ToArray();
		var west = east.Select(v => -v).ToArray();
		var plans = transport.PreparePlans(new[] { east, west }, default);
		var first = transport.CreateWorkspace(); var other = transport.CreateWorkspace();
		var source = areas.Select((area, cell) => area * (1 + ball.CellDirs[cell].X) * 25 / 1e6).ToArray();
		var before = (double[])source.Clone();
		transport.Move(plans[0], source, 1, first, default);
		var expected = (double[])first.Carried.Clone();
		transport.Move(plans[1], source, 1, first, default);
		Program.True(!first.Carried.SequenceEqual(expected), "Opposite wind plans produce distinct transport");
		transport.Move(plans[0], source, 1, other, default);
		Program.True(other.Carried.SequenceEqual(expected), "Separate evaluations can share immutable wind plans");
		transport.Move(plans[0], source, 1, first, default);
		Program.True(first.Carried.SequenceEqual(expected) && source.SequenceEqual(before),
			"Reusing a workspace clears its former month without mutating the source");
		transport.Move(plans[0], new double[source.Length], 1, first, default);
		Program.True(first.Carried.All(value => value == 0), "An empty month cannot retain water from a preceding month");
		using var canceled = new System.Threading.CancellationTokenSource(); canceled.Cancel();
		Program.Throws(() => transport.PreparePlans(new[] { east, west }, canceled.Token), "Canceled plan preparation stops");
	}
}
