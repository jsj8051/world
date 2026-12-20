using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>大陆弧的岩浆从有限地幔转入上盘基岩，按等效固体体积结算。</summary>
internal static class ArcAccretion
{
	internal static SculptingSurfaceState Accrete(Ball ball, SculptingSurfaceState surface,
		PlateBoundarySet boundaries, PlateBoundaryFields field, EvolutionSpec spec, double inlandKm,
		double availableKm3, out double addedKm3, CancellationToken cancellation)
	{
		addedKm3 = 0;
		if (spec == null || spec.ArcVolcanicRateKmPerMa <= 0 || availableKm3 <= 0 || surface.ContinentalCrust == null)
			return surface;
		var seeds = new List<int>();
		var strength = new float[surface.CellCount];
		for (int i = 0; i < boundaries.Edges.Length; i++)
		{
			if (field.EdgeKind[i] != BoundaryKind.Convergent) continue;
			var edge = boundaries.Edges[i];
			bool upperA = field.EdgeRoleA[i] == BoundarySideRole.Overriding;
			int upper = upperA ? edge.CellA : edge.CellB;
			int lower = upperA ? edge.CellB : edge.CellA;
			if (surface.CrustTypes[upper] != CrustType.Continental || surface.CrustTypes[lower] != CrustType.Oceanic) continue;
			if (strength[upper] == 0) seeds.Add(upper);
			strength[upper] = Math.Max(strength[upper], SculptingRelief.SubductionStrength(field.EdgeMotion[i], spec.ActiveSpeedKmPerMa));
		}
		if (seeds.Count == 0) return surface;
		var distance = DistanceFieldOps.Build(ball, seeds, i => strength[i], (float)(inlandKm + spec.ArcReachKm),
			(a,b) => surface.PlateOfCell[a] == surface.PlateOfCell[b] && surface.CrustTypes[b] == CrustType.Continental);
		double increment = spec.ArcVolcanicRateKmPerMa * (spec.StepYears / 1e6);
		var volumes = new double[surface.CellCount];
		double requested = 0;
		for (int i = 0; i < volumes.Length; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			if (distance.Src[i] < 0) continue;
			double weight = Math.Max(0, 1 - Math.Abs(distance.DistKm[i] - inlandKm) / spec.ArcReachKm);
			volumes[i] = surface.ContinentalCrust[i].AreaKm2 * increment * distance.Strength[i] * weight;
			requested += volumes[i];
		}
		if (requested <= 0) return surface;
		addedKm3 = Math.Min(availableKm3, requested);
		double fraction = addedKm3 / requested;
		var columns = surface.ContinentalCrust.ToArray();
		var heights = surface.HeightM.ToArray();
		double uplift = spec.IsostaticMetersPerKm(CrustType.Continental);
		var areas = ball.ExactCellAreasKm2;
		for (int i = 0; i < columns.Length; i++)
		{
			if (volumes[i] <= 0) continue;
			double added = volumes[i] * fraction;
			columns[i] = columns[i] with { VolumeKm3 = columns[i].VolumeKm3 + added };
			heights[i] += (float)(added * uplift / areas[i]);
		}
		return surface.WithRedistributedRock(heights, columns);
	}
}
