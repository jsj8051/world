using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>活动俯冲地形由当前法向速度支撑，裂谷和新生洋底沿用搬运时的张开记录。</summary>
internal static class SculptingRelief
{
	const double FullSubductionSpeedKmPerMa = 50;
	enum Profile { LandArc, OceanArc, Trench, Rift, Ridge }

	internal static float[] Apply(Ball ball, TerrainSpec spec, float[] heights,
		SculptingSurfaceTransportModule.Result transport, PlateBoundarySet boundaries, PlateBoundaryFields boundary,
		double? activeSpeedKmPerMa, CancellationToken cancellation)
	{
		if (transport.Coverage == null) return null;
		var surface = transport.Surface;
		var owners = transport.ContactOwners;
		var contacts = transport.Contacts;
		var strengths = new float[5][];
		var seeds = new List<int>[strengths.Length];
		for (int i = 0; i < strengths.Length; i++)
		{
			strengths[i] = new float[heights.Length];
			seeds[i] = new List<int>();
		}
		if (activeSpeedKmPerMa is double speed)
			MarkSubduction(boundaries, boundary, surface.CrustTypes, speed, Mark, cancellation);
		for (int cell = 0; cell < heights.Length; cell++)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			var contact = contacts[cell];
			if (contact is SculptingCrustContact.None or SculptingCrustContact.ContinentalCollision) continue;
			if (contact is SculptingCrustContact.ContinentalStretch or SculptingCrustContact.OceanSpreading)
			{
				// 亚格伸展已按减薄量沉降。仅为新生成的裂谷地表刻画额外的断陷地形。
				if (transport.SampledCells[cell] >= 0) continue;
				var opening = transport.Coverage.Openings[cell].Value;
				var profile = contact == SculptingCrustContact.OceanSpreading ? Profile.Ridge : Profile.Rift;
				float balance = MathF.Abs(opening.FirstDistance - opening.SecondDistance);
				Mark(profile, cell, (.25f + .75f / (1 + balance)) * Strength(opening.Width));
				continue;
			}
			// 无物理步长的几何调用只提供格宽，仍依赖本轮足迹重叠。
			if (activeSpeedKmPerMa.HasValue) continue;
			var impact = transport.Coverage.Collisions[cell];
			float force = Strength(impact.Strength);
			var uplift = contact == SculptingCrustContact.ContinentalMargin ? Profile.LandArc : Profile.OceanArc;
			bool bordersTrench = false;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				int other = owners[neighbor];
				if (other == owners[cell] || !IsOpponent(impact, other)) continue;
				if (contact == SculptingCrustContact.ContinentalMargin && surface.CrustTypes[neighbor] == CrustType.Oceanic)
				{
					Mark(Profile.Trench, neighbor, force);
					bordersTrench = true;
				}
			}
			Mark(uplift, cell, bordersTrench ? force : .45f * force);
		}

		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		// 裂谷的长期沉降已由壳厚投影。活动断陷同岛弧、海沟和洋脊一样只修饰当轮地表。
		var support = new float[heights.Length];
		float scale = TerrainManager.HeightScale(spec), sea = surface.SeaLevelM;
		var noise = new SphericalFbmNoise(3817, 1850, 3);
		// 有构造时间步的陆缘隆起由上盘缩短累积，保留较小的活动山弧响应。
		float arcFactor = activeSpeedKmPerMa.HasValue ? .04f : .16f;
		Paint(Profile.LandArc, spec.MountainArcBandKm, arcFactor * spec.MountainPeakM * spec.MountainArcCoef,
			activeSpeedKmPerMa.HasValue ? Math.Max(0, spec.MountainArcInlandKm) : .24f * Math.Max(spec.MountainArcBandKm, 2.2f * spacing));
		Paint(Profile.OceanArc, spec.MountainArcBandKm, .09f * spec.MountainPeakM);
		Paint(Profile.Trench, spec.TrenchBandKm, -.30f * spec.TrenchDepthM);
		Paint(Profile.Rift, spec.RiftBandKm, -.22f * spec.RiftDepthM);
		Paint(Profile.Ridge, spec.RidgeBandKm, .24f * spec.RidgeCrestRiseM);
		float floor = Math.Min(sea, (spec.OceanDeepestM - 3 * Math.Max(0, spec.TrenchDepthM)) * scale);
		float ceiling = sea + Math.Max(1000, spec.MountainPeakM * scale);
		for (int cell = 0; cell < heights.Length; cell++)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			float height = heights[cell];
			float projected = Math.Clamp(height + support[cell], Math.Min(floor, height), Math.Max(ceiling, height));
			if (contacts[cell] == SculptingCrustContact.OceanSpreading)
				projected = Math.Min(projected, MathF.BitDecrement(sea));
			support[cell] = projected - height;
			heights[cell] = projected;
		}

		return support;

		void Mark(Profile profile, int cell, float strength)
		{
			var field = strengths[(int)profile];
			if (field[cell] == 0) seeds[(int)profile].Add(cell);
			field[cell] = Math.Max(field[cell], strength);
		}

		void Paint(Profile profile, float configuredWidth, float amplitude, float inlandKm = 0)
		{
			var sources = seeds[(int)profile];
			if (sources.Count == 0 || configuredWidth <= 0 || amplitude == 0) return;
			float width = Math.Max(configuredWidth, 2.2f * spacing);
			var distance = DistanceFieldOps.Build(ball, sources, cell => strengths[(int)profile][cell], inlandKm + 1.28f * width,
				(from, to) => surface.CrustTypes[from] == surface.CrustTypes[to]
					&& (profile is Profile.Rift or Profile.Ridge || owners[from] == owners[to]));
			for (int cell = 0; cell < heights.Length; cell++)
			{
				if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
				if (distance.Src[cell] < 0) continue;
				float variation = noise.Sample(ball.CellDirs[cell]);
				float position = (distance.DistKm[cell] - inlandKm) / (width * (1 + .26f * variation));
				float fade = Math.Clamp(1 - MathF.Abs(position), 0, 1);
				float falloff = fade * fade * (3 - 2 * fade);
				float local = amplitude * distance.Strength[cell] * falloff * (1 + .22f * variation);
				support[cell] += scale * local;
			}
		}
	}

	static void MarkSubduction(PlateBoundarySet boundaries, PlateBoundaryFields field, IReadOnlyList<CrustType> crust,
		double activeSpeedKmPerMa, Action<Profile, int, float> mark, CancellationToken cancellation)
	{
		for (int index = 0; index < boundaries.Edges.Length; index++)
		{
			if ((index & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			if (field.EdgeKind[index] != BoundaryKind.Convergent) continue;
			var edge = boundaries.Edges[index];
			bool aRides = field.EdgeRoleA[index] == BoundarySideRole.Overriding;
			int lower = aRides ? edge.CellB : edge.CellA;
			if (crust[lower] != CrustType.Oceanic) continue;
			int upper = aRides ? edge.CellA : edge.CellB;
			float strength = SubductionStrength(field.EdgeMotion[index], activeSpeedKmPerMa);
			mark(crust[upper] == CrustType.Continental ? Profile.LandArc : Profile.OceanArc, upper, strength);
			mark(Profile.Trench, lower, strength);
		}
	}

	internal static float SubductionStrength(float motion, double activeSpeedKmPerMa)
		=> (float)Math.Clamp(-motion * activeSpeedKmPerMa / PlateBoundaryOps.ActiveMotion / FullSubductionSpeedKmPerMa, 0, 1);

	static float Strength(float motion) => Math.Clamp(.35f + .22f * motion, .35f, 1.7f);

	static bool IsOpponent(SculptingCoverage.Collision impact, int plate)
	{
		foreach (var opponent in impact.Opponents)
			if (opponent.Plate == plate) return true;
		return false;
	}
}
