using System;
using System.Collections.Generic;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>限制大陆长波场在陆壳采样区域的整体偏移，保留中小尺度起伏和自由板抬升。</summary>
internal static class ContinentalReliefAmplitude
{
	internal static void Limit(Ball ball, TerrainSpec terrain, bool[] continental, LandFieldOps.Field land)
	{
		if (terrain.LandBaseM <= 0 || terrain.LargeVariationM == 0) return;
		var samples = new List<(double, double)>();
		var areas = ball.ExactCellAreasKm2;
		for (int i = 0; i < continental.Length; i++)
			if (continental[i])
				samples.Add((land.Inland[i], areas[i]));
		double median = WeightedQuantile.InPlace(samples, .5) ?? 0;
		double bias = Math.Abs(median * terrain.LargeVariationM);
		if (bias <= terrain.LandBaseM) return;
		// 整个长波场使用同一倍率，保留零点、谷脊顺序和连贯性。岸坡过渡在此之后执行。
		float reduction = (float)(terrain.LargeVariationM * (1 - terrain.LandBaseM / bias));
		for (int i = 0; i < continental.Length; i++)
			if (continental[i]) land.HeightM[i] -= reduction * land.Inland[i];
	}
}
