using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal sealed class MountainBeltTracker(Ball ball, double[] area, EvolutionSpec spec)
{
	internal sealed record Belt(int[] Cells, double FootprintKm2, double SpanKm, int Streak);
	readonly TerrainRegions _regions = new(ball, area);
	readonly SphericalCellOverlap _geometry = new(ball);
	List<Belt> _previous = new();
	long _lastRound;
	internal bool Persistent => _previous.Any(b => b.Streak >= 3);

	internal object Measure(SculptingSurfaceState surface, PlateMovementResult movement)
	{
		double uplift = spec.IsostaticMetersPerKm(CrustType.Continental);
		var high = new bool[area.Length];
		var rockOnly = new bool[area.Length];
		double peakRoot = 0;
		for (int i = 0; i < area.Length; i++)
		{
			if (surface.CrustTypes[i] != CrustType.Continental) continue;
			double root = surface.ContinentalCrust[i].ThicknessAnomalyKm(spec.InitialContinentalThicknessKm, area[i]);
			peakRoot = Math.Max(peakRoot, root);
			high[i] = root > 0 && surface.HeightM[i] - surface.SeaLevelM >= 1800;
			rockOnly[i] = high[i] && surface.BaseHeightM[i] - surface.SeaLevelM + root * uplift >= 1800;
		}
		var belts = _regions.Components(high).Select(c => new Belt(c,
			c.Sum(i => surface.ContinentalCrust[i].AreaKm2), _regions.SpanKm(c), 1)).OrderByDescending(b => b.SpanKm).ToList();
		var qualifying = belts.Where(b => b.SpanKm >= 300).ToList();
		if (_lastRound + 1 == movement.Round.Index && _previous.Count > 0 && qualifying.Count > 0)
			Match(qualifying, surface, movement);
		_previous = qualifying;
		_lastRound = movement.Round.Index;
		return new
		{
			MaxRootKm = peakRoot, MaximumSpanKm = belts.FirstOrDefault()?.SpanKm ?? 0,
			BedrockOnlySpanKm = _regions.Components(rockOnly).Select(_regions.SpanKm).DefaultIfEmpty().Max(),
			Belts = qualifying.Select(b => new
			{
				b.SpanKm, b.Streak, b.FootprintKm2, AreaKm2 = b.Cells.Sum(i => area[i]),
				Cells = b.Cells.Select(i => ball.CellIds[i].ToString("x")).ToArray()
			}).ToArray()
		};
	}

	void Match(List<Belt> current, SculptingSurfaceState surface, PlateMovementResult movement)
	{
		var motion = new SculptingMotionSampler(ball, movement);
		var source = movement.Source.Surface;
		var targets = new Dictionary<int, int>();
		for (int i = 0; i < current.Count; i++)
			foreach (int cell in current[i].Cells) targets.Add(cell, i);
		var parts = new List<SphericalCellOverlap.Overlap>();
		foreach (var belt in _previous)
		{
			var covered = new Dictionary<int, double>();
			foreach (int cell in belt.Cells)
			{
				_geometry.Project(cell, motion.SourceRotation(cell), parts);
				double scale = source.ContinentalCrust[cell].AreaKm2 / _geometry.CellArea(cell);
				foreach (var part in parts)
					if (targets.ContainsKey(part.Cell))
						covered[part.Cell] = covered.GetValueOrDefault(part.Cell) + part.Area * scale;
			}
			var overlap = new double[current.Count];
			foreach (var (cell, km2) in covered)
				overlap[targets[cell]] += Math.Min(km2, surface.ContinentalCrust[cell].AreaKm2);
			for (int i = 0; i < current.Count; i++)
			{
				var next = current[i];
				double smaller = Math.Min(belt.FootprintKm2, next.FootprintKm2);
				if (smaller > 0 && overlap[i] >= .5 * smaller)
					current[i] = next with { Streak = Math.Max(next.Streak, belt.Streak + 1) };
			}
		}
	}
}
