using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>在相向的山壁间展宽已有深盆。保留原有盆底高度，不开凿新内流区。</summary>
internal static class MountainBasin
{
	internal static void WidenFloors(Ball ball, float[] height, bool[] terminals, float sea)
	{
		float scale = Math.Min(1, 65f / (float)SpatialScale.Of(ball).NeighborCenterKm);
		for (int bottom = 0; bottom < height.Length; bottom++)
		{
			if (!terminals[bottom] || !BetweenWalls(ball, bottom, height, sea)) continue;
			float floor = height[bottom];
			foreach (int bank in ball.CellNeighbors[bottom])
			{
				float rise = height[bank] - floor;
				if (rise <= 0 || rise >= 270 || terminals[bank]) continue;
				float sill = OuterSlope(ball, height, bottom, bank);
				// 岸格外侧仍要爬升。通往相邻低地的垭口和临海侧不作下切。
				float weight = MathOps.Smoothstep(0, 110, sill - height[bank])
					* (1 - MathOps.Smoothstep(130, 270, rise));
				height[bank] = Math.Max(MathF.BitIncrement(floor), height[bank] - scale * 0.78f * rise * weight);
			}
		}
	}

	static float OuterSlope(Ball ball, float[] height, int bottom, int bank)
	{
		float lowest = float.PositiveInfinity;
		foreach (int j in ball.CellNeighbors[bank])
			if (j != bottom && ball.CellNeighbors[bottom].AsSpan().IndexOf(j) < 0)
				lowest = Math.Min(lowest, height[j]);
		return lowest;
	}

	static bool BetweenWalls(Ball ball, int bottom, float[] height, float sea)
	{
		float threshold = Math.Max(sea + 900, height[bottom] + 400);
		var center = ball.CellDirs[bottom];
		foreach (int i in ball.CellNeighbors[bottom])
		foreach (int a in ball.CellNeighbors[i])
		{
			if (height[a] < threshold) continue;
			var direction = (ball.CellDirs[a] - center).Normalized();
			foreach (int j in ball.CellNeighbors[bottom])
			foreach (int b in ball.CellNeighbors[j])
				if (height[b] >= threshold && direction.Dot((ball.CellDirs[b] - center).Normalized()) < -0.5f)
					return true;
		}
		return false;
	}
}
