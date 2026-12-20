using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal sealed class EarthlikeSuite : ITestSuite
{
	public string Name => "earthlike";
	public int Order => 22;
	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("陆壳长波偏移受限且保留独立地形细节", ContinentalNoiseBias),
		new TestCase("面积分位数按实际权重处理端点和空集合", QuantileWeights),
	};

	static void QuantileWeights()
	{
		var samples = new List<(double, double)> { (12, 1), (5, 5), (1, 1), (0, 0), (20, 0) };
		Program.True(WeightedQuantile.InPlace(samples, 0) == 1 && WeightedQuantile.InPlace(samples, 1) == 12
			&& WeightedQuantile.InPlace(samples, .5) == 5, "忽略无面积样本");
		Program.True(WeightedQuantile.InPlace(new(), .5) == null, "空样本无中位数");
		Program.Throws(() => WeightedQuantile.InPlace(new() { (2, -1) }, .5), "拒绝负权重");
	}

	static void ContinentalNoiseBias()
	{
		var ball = new Ball(0, 2);
		var spec = new TerrainSpec { LandBaseM = 10, LargeVariationM = 40 };
		int n = ball.CellIds.Length;
		var continental = Enumerable.Repeat(true, n).ToArray();
		continental[0] = false;
		foreach (float noise in new[] { .1f, -.5f, .5f })
		{
			var large = Enumerable.Repeat(noise, n).ToArray();
			large[1] = 0;
			var height = large.Select((v, i) => v * spec.LargeVariationM + i).ToArray();
			float first = height[0];
			ContinentalReliefAmplitude.Limit(ball, spec, continental, new LandFieldOps.Field(height, large));
			Program.True(height[0] == first && height[1] == 1, "洋底和原有长波零点不变");
			for (int i = 2; i < n; i++)
				Program.Near(height[i] - i, Math.Clamp(noise * 40, -10, 10), .0001, "只收敛过强的大陆偏移");
		}
	}
}
