using System;

namespace World.Logic;

/// <summary>一次侵蚀过程独占的临时列。每遍重建流向，只复用存储，不跨轮持有。</summary>
internal sealed class SedimentTransportBuffers(int count)
{
	internal int[] UpstreamCount { get; } = new int[count];
	internal int[] Ready { get; } = new int[count];
	internal double[] Runoff { get; } = new double[count];
	internal double[] SedimentKm3 { get; } = new double[count];
	internal double[] ChangedHeightM { get; } = new double[count];
	internal double[] UpstreamCeilingM { get; } = new double[count];

	internal void BeginPass()
	{
		Array.Clear(UpstreamCount);
		Array.Clear(SedimentKm3);
		Array.Fill(UpstreamCeilingM, double.PositiveInfinity);
		// 高度和径流逐格覆盖，队列从空区间开始。
	}
}
