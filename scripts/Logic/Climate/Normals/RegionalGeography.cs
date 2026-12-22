using System;
using System.Threading;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>与实际海陆掩码绑定的区域场，气候和环流共享同一次计算。</summary>
internal sealed class RegionalGeographyMap(ClimateGrid grid, RegionalGeography[] cells)
{
	internal ClimateGrid Grid => grid;
	internal RegionalGeography this[int cell] => cells[cell];
}

/// <summary>区域陆地覆盖率及指向大陆内部的切向梯度。平滑海陆边界，保留细层真实海岸和岛屿。</summary>
internal readonly record struct RegionalGeography(float LandFraction, Vector3 Inland)
{
	const float RegionKm = 650;

	/// <summary>按父格汇总细格数量，陆格数除以总格数。此处没有按真实面积加权。</summary>
	internal static float[] LandFractionByCount(ClimateGrid grid, CoarseLayer coarse)
	{
		var fraction = new float[coarse.Count];
		var count = new int[coarse.Count];
		for (int i = 0; i < grid.Count; i++)
		{
			int parent = coarse.CoarseOfCell[i];
			count[parent]++;
			if (grid.Land[i]) fraction[parent]++;
		}
		for (int i = 0; i < count.Length; i++) fraction[i] /= count[i];
		return fraction;
	}

	internal static RegionalGeographyMap Build(ClimateGrid grid, CancellationToken token)
	{
		var coarse = grid.RegionalLayer();
		var fraction = LandFractionByCount(grid, coarse);

		int radius = Math.Max(1, (int)Math.Ceiling(2 * RegionKm / coarse.NeighborKm));
		var regional = SphericalGaussian.Smooth(fraction, coarse.Dirs, coarse.Neighbors,
			PlanetGeometry.PhysicalRadiusKm, RegionKm, radius, token);
		var inland = new Vector3[coarse.Count];
		for (int i = 0; i < coarse.Count; i++)
		{
			var direction = coarse.Dirs[i];
			var gradient = Vector3.Zero;
			foreach (int j in coarse.Neighbors[i])
				gradient += (coarse.Dirs[j] - direction).Normalized() * (regional[j] - regional[i]);
			// 将锐利的长直海岸附近的陆地比例梯度归一到约 1。
			float scale = (float)(5 * RegionKm / (coarse.NeighborKm * coarse.Neighbors[i].Length));
			inland[i] = (gradient - direction * gradient.Dot(direction)) * scale;
		}

		var result = new RegionalGeography[grid.Count];
		float support = (float)(1.3 * coarse.NeighborKm / PlanetGeometry.PhysicalRadiusKm);
		BackgroundParallelism.ForRanges(grid.Count, 2048, token, (start, end) =>
		{
			for (int i = start; i < end; i++)
			{
				// 按到粗格中心的实际距离混合，防止父格六边形出现在风和雨的分布中。
				int center = coarse.CoarseOfCell[i];
				Vector3 r = grid.Dirs[i];
				float sum = 0, cover = 0;
				var toward = Vector3.Zero;
				Accumulate(center);
				foreach (int j in coarse.Neighbors[center]) Accumulate(j);
				toward -= r * toward.Dot(r);
				result[i] = new(cover / sum, toward / Math.Max(sum, toward.Length()));

				void Accumulate(int j)
				{
					float w = Math.Max(0, 1 - (coarse.Dirs[j] - r).LengthSquared() / (support * support));
					w *= w;
					sum += w;
					cover += w * regional[j];
					toward += w * inland[j];
				}
			}
		});
		return new RegionalGeographyMap(grid, result);
	}

	/// <summary>由纬向流带和海盆侧缘直接构造表层环流。经向流决定寒暖流的显示。</summary>
	internal static OceanCurrentModel SurfaceCurrents(ClimateGrid grid, RegionalGeographyMap region,
		float spin, CancellationToken token)
	{
		var direction = new Vector3[grid.Count];
		var strength = new float[grid.Count];
		var warmth = new float[grid.Count];
		BackgroundParallelism.ForRanges(grid.Count, 2048, token, (start, end) =>
		{
			for (int i = start; i < end; i++)
			{
				if (grid.Land[i]) continue;
				var r = grid.Dirs[i];
				var north = TangentField.NorthTangent(r);
				var east = TangentField.EastTangent(r, north);
				float latitude = Math.Abs(grid.LatDeg(i));
				float gyre = MathOps.Smoothstep(3, 18, latitude) * (1 - MathOps.Smoothstep(48, 68, latitude));
				float drift = 2 * MathOps.Smoothstep(15, 42, latitude) - 1 - 1.4f * MathOps.Smoothstep(60, 78, latitude);
				var shore = region?[i].Inland ?? Vector3.Zero;
				float poleward = -shore.Dot(east) * gyre;
				var flow = east * drift + north * (Math.Sign(r.Y) * poleward * 1.65f);
				// 将横穿海岸的分量逐渐转为沿岸流。
				flow = (flow - shore * flow.Dot(shore)) * spin;
				float speed = flow.Length();
				if (speed < 1e-5f) continue;
				// 海岸遮挡几乎抵消横向流时，归一化会放大浮点径向误差。
				var unit = flow / speed;
				float radial = unit.Dot(r);
				direction[i] = Math.Abs(radial) > 1e-5f ? (unit - r * radial).Normalized() : unit;
				strength[i] = Math.Clamp(speed * 0.55f, 0, 1);
				warmth[i] = Math.Clamp(direction[i].Dot(north) * Math.Sign(r.Y) * gyre * 1.5f, -1, 1) * strength[i];
			}
		});
		return new OceanCurrentModel(ReadOnlyColumn.Own(direction), ReadOnlyColumn.Own(warmth), ReadOnlyColumn.Own(strength));
	}
}
