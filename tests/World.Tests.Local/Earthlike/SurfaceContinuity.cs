using System;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>分别在原坐标和随地壳移动的初始陆地格心上比较海陆。示踪点按原格面积计权。</summary>
internal sealed class SurfaceContinuity(Ball ball, SculptingSurfaceState initial, double[] areas)
{
	readonly int[] _source = Enumerable.Range(0, areas.Length)
		.Where(i => initial.HeightM[i] > initial.SeaLevelM).ToArray();
	readonly Vector3[] _points = (Vector3[])ball.CellDirs.Clone();
	readonly int[] _current = Enumerable.Range(0, areas.Length).ToArray();

	internal void Advance(PlateMovementResult movement)
	{
		var sampler = new SculptingMotionSampler(ball, movement);
		foreach (int i in _source)
		{
			var p = _points[i];
			var (x,y,z) = RotationOps.Apply(sampler.SourceRotation(_current[i]), p.X, p.Y, p.Z);
			_points[i] = new Vector3((float)x, (float)y, (float)z);
			_current[i] = BallGeoIndex.CellAt(ball, _points[i]);
		}
	}

	internal sealed record Comparison(double UnchangedLandSeaFraction, double OriginalLandStillDryFraction,
		double LandIntersectionOverUnion, double? OriginalCoastStillCoastFraction,
		double TracedLandStillDryFraction, double MeanNetDisplacementKm, double EmergedKm2, double DrownedKm2);

	internal Comparison Measure(SculptingSurfaceState surface)
	{
		double dry = 0, shared = 0, emerged = 0, coast = 0, coastKept = 0, traced = 0, distance = 0;
		bool OriginalLand(int i) => initial.HeightM[i] > initial.SeaLevelM;
		bool Land(int i) => surface.HeightM[i] > surface.SeaLevelM;
		for (int i = 0; i < areas.Length; i++)
		{
			double area = areas[i];
			if (!OriginalLand(i))
			{
				if (Land(i)) emerged += area;
				continue;
			}
			dry += area;
			if (Land(i)) shared += area;
			if (Land(_current[i])) traced += area;
			distance += area * SpatialScale.DistanceKm(ball.CellDirs[i], _points[i]);
			if (ball.CellNeighbors[i].All(OriginalLand)) continue;
			coast += area;
			if (Land(i) && !ball.CellNeighbors[i].All(Land)) coastKept += area;
		}
		if (dry == 0) throw new InvalidOperationException("初始世界没有可追踪的陆地");
		return new(1 - (dry - shared + emerged) / areas.Sum(), shared / dry, shared / (dry + emerged),
			coast > 0 ? coastKept / coast : null, traced / dry, distance / dry, emerged, dry - shared);
	}
}
