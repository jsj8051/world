using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>在气候生成之前按天然汇水面积刻出河谷。只修改具有下坡出口的河段，不决定河流是否有水。</summary>
internal static class ValleyCarver
{
	const double MinimumCatchmentKm2 = 12000;
	const double MainValleyKm2 = 240000;
	const float BankFraction = 0.2f;
	const float MaximumDropFraction = 0.4f;

	internal static float[] Carve(Ball ball, float[] surface, float sea, float plainsIncisionM)
	{
		var result = (float[])surface.Clone();
		if (plainsIncisionM <= 0) return result;
		var plan = new HydrologyRoutingPlan(ball, surface, sea, useFill: false);
		int[] downstream = plan.Flow.Downstream;
		var strength = ChannelStrength(ball, plan);
		for (int k = plan.UpstreamFirst.Length - 1; k >= 0; k--)
		{
			int cell = plan.UpstreamFirst[k];
			int next = downstream[cell];
			if (next < 0 || plan.Flow.IsOcean[next]) continue;
			// 只在直接汇入主槽的坡面上展宽，避免跨越分水岭。
			float weight = Math.Max(strength[cell], BankFraction * strength[next]);
			if (weight <= 0 || BordersWater(ball, cell, plan)) continue;
			float drop = surface[cell] - surface[next];
			if (drop <= 0) continue;
			// 平缓河段浅切，山区受可用落差限制。由下游向上游计算，保留正坡降。
			float depth = weight * (plainsIncisionM + 0.25f * drop);
			float available = MaximumDropFraction * (surface[cell] - result[next]);
			result[cell] = Math.Max(MathF.BitIncrement(result[next]), surface[cell] - Math.Min(depth, available));
		}
		return result;
	}

	static float[] ChannelStrength(Ball ball, HydrologyRoutingPlan plan)
	{
		var areas = ball.ExactCellAreasKm2;
		var catchment = areas.ToArray();
		var strength = new float[areas.Length];
		foreach (int cell in plan.UpstreamFirst)
		{
			int next = plan.Flow.Downstream[cell];
			if (next < 0) continue;
			catchment[next] += catchment[cell];
			double upstream = catchment[cell] - areas[cell];
			strength[cell] = MathOps.Smoothstep(0, 1,
				(float)(Math.Log(Math.Max(1, upstream / MinimumCatchmentKm2)) / Math.Log(MainValleyKm2 / MinimumCatchmentKm2)));
		}
		return strength;
	}

	static bool BordersWater(Ball ball, int cell, HydrologyRoutingPlan plan)
	{
		foreach (int neighbor in ball.CellNeighbors[cell])
			if (plan.Flow.Downstream[neighbor] < 0) return true;
		return false;
	}
}
