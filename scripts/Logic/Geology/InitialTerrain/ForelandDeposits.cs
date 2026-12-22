using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>用上游高地面积估算山前堆积，抬升低洼谷底。只塑造地形，不计算径流或多年泥沙。</summary>
internal static class ForelandDeposits
{
	const float HighlandM = 900f;
	const float FoothillM = 600f;
	const double MinimumFootprintKm2 = 50_000;
	const float MaximumDepthFraction = 0.36f;

	internal static float[] Shape(Ball ball, float[] height, float[] spill, float sea)
	{
		var (valley, count) = GridConnectivity.Components(ball,
			i => spill[i] > height[i] && spill[i] - sea < HighlandM);
		if (count == 0) return height;

		var feeders = HighlandSourcesKm2(ball, height, spill, sea, valley, count);
		var area = ball.ExactCellAreasKm2;
		var footprint = new double[count];
		var depth = new float[count];
		for (int i = 0; i < valley.Length; i++)
		{
			int v = valley[i];
			if (v < 0) continue;
			footprint[v] += area[i];
			depth[v] = Math.Max(depth[v], spill[i] - height[i]);
		}

		// 同一片洼地按相同比例收浅，保留内部高差。深盆地和缺乏高地来源的低地不动。
		var fraction = new float[count];
		for (int v = 0; v < count; v++)
		{
			float supply = (float)(feeders[v] / Math.Max(MinimumFootprintKm2, footprint[v]));
			fraction[v] = MaximumDepthFraction * MathOps.Smoothstep(0.02f, 0.35f, supply)
				* (1 - MathOps.Smoothstep(330, 550, depth[v]));
		}
		var result = (float[])height.Clone();
		for (int i = 0; i < valley.Length; i++)
			if (valley[i] >= 0)
				result[i] += fraction[valley[i]] * (spill[i] - height[i]);
		return result;
	}

	// 沿临时溢流面找到第一处低地洼地。每格高地只计一次；已走过的路径直接复用终点。
	static double[] HighlandSourcesKm2(Ball ball, float[] height, float[] spill, float sea, int[] valley, int count)
	{
		const int Unvisited = -2;
		var next = new int[height.Length];
		Array.Fill(next, Unvisited);
		var area = ball.ExactCellAreasKm2;
		var sources = new double[count];
		for (int i = 0; i < height.Length; i++)
		{
			// 山麓平滑过渡到高地，避免一格越过高地线就突然增减整格来沙。洼地自身不供沙。
			float elevation = height[i] - sea;
			if (elevation <= FoothillM || valley[i] >= 0) continue;
			int end = i;
			while (end >= 0 && valley[end] < 0)
			{
				if (next[end] == Unvisited)
					next[end] = spill[end] <= sea ? -1 : GridConnectivity.LowestDownhillNeighbor(ball, spill, end);
				end = next[end];
			}
			if (end >= 0) sources[valley[end]] += area[i] * MathOps.Smoothstep(FoothillM, HighlandM, elevation);
			for (int cell = i; cell != end;)
			{
				int downstream = next[cell];
				next[cell] = end;
				cell = downstream;
			}
		}
		return sources;
	}
}
