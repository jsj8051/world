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

	internal static float[] Carve(ValleyDrainage drainage, float plainsIncisionM, bool formAlluvialPlains)
	{
		var surface = drainage.ElevationM;
		var result = surface.ToArray();
		if (plainsIncisionM <= 0) return result;
		var downstream = drainage.Downstream;
		var upstream = drainage.UpstreamAreaKm2;
		var strength = new float[upstream.Length];
		for (int i = 0; i < strength.Length; i++) strength[i] = ChannelStrength(upstream[i]);
		var order = drainage.LandUpstreamFirst;
		for (int k = order.Length - 1; k >= 0; k--)
		{
			int cell = order[k];
			int next = downstream[cell];
			if (next < 0 || drainage.IsOcean[next]) continue;
			// 只在直接汇入主槽的坡面上展宽，避免跨越分水岭。
			float weight = Math.Max(strength[cell], BankFraction * strength[next]);
			if (weight <= 0 || BordersWater(drainage.Grid, cell, downstream)) continue;
			float drop = surface[cell] - surface[next];
			if (drop <= 0) continue;
			// 平缓河段浅切，山区受可用落差限制。由下游向上游计算，保留正坡降。
			float depth = weight * (plainsIncisionM + 0.25f * drop);
			float available = MaximumDropFraction * (surface[cell] - result[next]);
			result[cell] = Math.Max(MathF.BitIncrement(result[next]), surface[cell] - Math.Min(depth, available));
			if (formAlluvialPlains)
				result[cell] = AlluvialPlain.BankHeightM(result[cell], result[next], drainage.SeaLevelM, upstream[cell], upstream[next]);
		}
		return result;
	}

	static float ChannelStrength(double upstreamKm2) => MathOps.Smoothstep(0, 1,
		(float)(Math.Log(Math.Max(1, upstreamKm2 / MinimumCatchmentKm2)) / Math.Log(MainValleyKm2 / MinimumCatchmentKm2)));

	static bool BordersWater(Ball ball, int cell, ReadOnlySpan<int> downstream)
	{
		foreach (int neighbor in ball.CellNeighbors[cell])
			if (downstream[neighbor] < 0) return true;
		return false;
	}
}
