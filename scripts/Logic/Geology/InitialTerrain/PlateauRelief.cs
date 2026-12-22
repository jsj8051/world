using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>用高原底座区分台面和坡折。只向同一台面的邻格平滑，不跨越崖壁或山脊。</summary>
internal static class PlateauRelief
{
	// 高度与造山场一致，使用基准米。
	internal static float OffsetM(Ball ball, int cell, float[] elevation, HighlandOps.Field highlands)
	{
		float platform = highlands.PlateauM[cell];
		float h = elevation[cell];
		float weight = MathOps.Smoothstep(10, 38, platform) * MathOps.Smoothstep(28, 52, h)
			* (1 - MathOps.Smoothstep(14, 58, highlands.MountainM[cell]));
		if (weight <= 0) return 0;
		float sum = 0, support = 0, rim = 0, descent = 0;
		foreach (int j in ball.CellNeighbors[cell])
		{
			if (elevation[j] <= 0) return 0;
			float step = platform - highlands.PlateauM[j];
			float drop = h - elevation[j];
			descent = Math.Max(descent, drop);
			float similar = (1 - MathOps.Smoothstep(4, 14, Math.Abs(step)))
				* (1 - MathOps.Smoothstep(6, 12, Math.Abs(drop)));
			sum += similar * drop;
			support += similar;
			// 底座和地面同时向外下降时突出上缘，保留原有的河谷缺口。
			rim = Math.Max(rim, MathOps.Smoothstep(5, 24, step) * MathOps.Smoothstep(3, 16, drop));
		}
		// 洼地交给盆地排水判断。上抬仅限本来就有下坡出口的台面，避免将低谷填成台地。
		float offset = 4.5f * rim - 0.72f * sum / (1 + support);
		if (offset < 0) offset *= 1 - MathOps.Smoothstep(9, 16, descent);
		if (offset > 0) offset = Math.Min(offset, 0.35f * descent) * MathOps.Smoothstep(42, 62, h);
		return weight * offset;
	}
}
