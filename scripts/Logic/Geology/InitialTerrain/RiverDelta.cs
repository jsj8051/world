using System;
using System.Collections.Generic;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>把大流域低岸河口前方的浅滩抬成向海展宽的沉积扇。新陆面交由最终水文重新定流向。</summary>
internal static class RiverDelta
{
	const double MinimumUpstreamKm2 = 150_000;
	const float MaximumShelfDepthM = 120;
	const float MaximumMouthHeightM = 95;

	internal static void ExtendMouths(Ball ball, ReadOnlySpan<int> downstream, ReadOnlySpan<bool> isOcean,
		ReadOnlySpan<double> upstreamKm2, float[] height, float sea)
	{
		if (SpatialScale.Of(ball).NeighborCenterKm > 110) return;
		for (int mouth = 0; mouth < height.Length; mouth++)
		{
			if (upstreamKm2[mouth] < MinimumUpstreamKm2 || height[mouth] - sea > MaximumMouthHeightM) continue;
			int next = downstream[mouth];
			if (next < 0 || !isOcean[next]) continue;
			int feeder = -1;
			foreach (int j in ball.CellNeighbors[mouth])
				if (downstream[j] == mouth && (feeder < 0 || upstreamKm2[j] > upstreamKm2[feeder]))
					feeder = j;
			if (feeder < 0) continue;
			float size = MathOps.Smoothstep(0, 1, (float)Math.Log10(upstreamKm2[mouth] / MinimumUpstreamKm2));
			float coast = 1 - MathOps.Smoothstep(35, MaximumMouthHeightM, height[mouth] - sea);
			float reach = (48 + 64 * size) * coast;
			BuildFan(ball, height, sea, mouth, feeder, reach);
		}
	}

	static void BuildFan(Ball ball, float[] height, float sea, int mouth, int feeder, float reachKm)
	{
		var center = ball.CellDirs[mouth];
		var axis = (center - ball.CellDirs[feeder]).Normalized();
		var frontier = new Queue<int>();
		frontier.Enqueue(mouth);
		while (frontier.TryDequeue(out int cell))
		foreach (int j in ball.CellNeighbors[cell])
		{
			if (height[j] > sea || sea - height[j] >= MaximumShelfDepthM) continue;
			var point = ball.CellDirs[j];
			float forward = axis.Dot((point - center).Normalized());
			if (forward < 0.05f) continue;
			float shelf = 1 - MathOps.Smoothstep(35, MaximumShelfDepthM, sea - height[j]);
			double distance = SpatialScale.DistanceKm(center, point);
			if (distance > reachKm * (0.76f + 0.24f * forward) * shelf) continue;
			if (!OpenShore(ball, height, j, sea, out float lowest)) continue;
			// 保持已有岸格的下坡出口。贴近海平面而没有可用浮点高度时，保留水道。
			float delta = sea + Math.Min(0.72f * (lowest - sea), 11f - 0.08f * (float)distance);
			if (delta <= sea || delta >= lowest) continue;
			height[j] = delta;
			frontier.Enqueue(j);
		}
	}

	// H3 一环构成闭环，邻居数组没有环序。海陆恰好切换两次，才不会堵塞海峡或连接两岸。
	static bool OpenShore(Ball ball, float[] height, int cell, float sea, out float lowest)
	{
		var ring = ball.CellNeighbors[cell];
		int transitions = 0, open = 0;
		lowest = float.PositiveInfinity;
		foreach (int neighbor in ring)
		{
			if (height[neighbor] <= sea)
			{
				open++;
				continue;
			}
			lowest = Math.Min(lowest, height[neighbor]);
			foreach (int j in ball.CellNeighbors[neighbor])
				if (height[j] <= sea && ring.AsSpan().IndexOf(j) >= 0) transitions++;
		}
		return open >= 3 && transitions == 2;
	}
}
