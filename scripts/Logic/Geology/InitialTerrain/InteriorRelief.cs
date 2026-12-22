using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>按排水后的局部高差连接平原和丘陵。以实际米控制低地、山前和高地之间的过渡。</summary>
internal static class InteriorRelief
{
	internal static void Shape(Ball ball, float[] height, float sea, bool[] terminals)
	{
		var source = (float[])height.Clone();
		for (int i = 0; i < height.Length; i++)
		{
			float elevation = source[i] - sea;
			if (elevation <= 0 || elevation >= 900 || terminals[i]) continue;
			height[i] = SlopeHeight(ball.CellNeighbors[i], source, terminals, source[i], sea);
		}
	}

	static float SlopeHeight(ReadOnlyRow<int> neighbors, float[] source, bool[] terminals, float h, float sea)
	{
		float sum = 0, low = h, high = h;
		float down = float.PositiveInfinity, up = float.PositiveInfinity;
		foreach (int j in neighbors)
		{
			float other = source[j];
			if (other <= sea || terminals[j] || other == h) return h;
			low = Math.Min(low, other);
			high = Math.Max(high, other);
			sum += other - h;
			if (other < h) down = Math.Min(down, h - other);
			else up = Math.Min(up, other - h);
		}
		if (low == h) return h;
		float relief = high - low;
		// 平原收缓凸起。海拔升高后保留丘陵起伏，大落差处收缓向山地过渡的坡面。
		float hills = MathOps.Smoothstep(210, 400, h - sea);
		float rolling = -0.42f + 1.12f * MathOps.Smoothstep(140, 340, relief);
		float blend = 0.63f + hills * (rolling - 0.63f);
		float offset = blend * (sum / neighbors.Length) * (1 - MathOps.Smoothstep(580, 900, h - sea))
			* (1 - MathOps.Smoothstep(360, 650, relief));
		// 各格最多用掉相邻高差的四成，双方同时收坡仍留有出口。极小坡差避免浮点舍入抹平。
		float gap = offset > 0 ? up : down;
		if (gap <= 8 * (MathF.BitIncrement(h) - h)) return h;
		return h + Math.Clamp(offset, -0.4f * down, 0.4f * up);
	}
}
