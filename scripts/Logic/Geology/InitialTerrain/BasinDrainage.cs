using System;
using System.Linq;
using World.H3Grid;

namespace World.Logic;

/// <summary>为静态地表确定内流终点，疏通浅洼。之后所有径流只沿实际河床下降。</summary>
internal static class BasinDrainage
{
	// 单位为地表实际米。超过疏通深度的封闭洼地有独立的内流终点。
	const float MaximumSpillRiseM = 160f;
	const float MaximumSillCutM = 80f;

	internal static float[] Shape(Ball ball, float[] height, float sea)
	{
		var spill = (float[])height.Clone();
		HydrologyRoutingSurface.PriorityFloodFill(ball, spill, sea);
		var terminals = DeepBasins(ball, height, spill);

		// 从海洋和深盆底共同寻找最低出口。内流区无须跨越外围山脊。
		var channel = (float[])height.Clone();
		HydrologyRoutingSurface.PriorityFloodFill(ball, channel, sea, terminals);
		var flow = new HydrologyFlowTopology(ball, channel, sea);
		int[] order = Enumerable.Range(0, height.Length).Where(i => height[i] > sea)
			.OrderBy(i => channel[i]).ToArray();
		var floor = new float[height.Length];
		foreach (int i in order)
		{
			int next = flow.Downstream[i];
			// 固定海岸及深盆底部。其余河床必须高于下游可挖到的最低高度。
			if (next < 0 || flow.IsOcean[next] || AdjacentToTerminal(ball, i, terminals))
				floor[i] = height[i];
			else
				floor[i] = Math.Max(height[i] - MaximumSillCutM, MathF.BitIncrement(floor[next]));
		}
		// 从上游向下游传递河床上限。浅洼优先分摊到谷底抬升与鞍部下切，
		// 汇合处满足所有支流的限制，避免在填洼面上有水而真实地图上逆坡。
		for (int k = order.Length - 1; k >= 0; k--)
		{
			int i = order[k];
			float rise = channel[i] - height[i];
			if (rise > 0) channel[i] = Math.Max(floor[i], height[i] + 0.5f * rise);
			int next = flow.Downstream[i];
			if (next < 0 || flow.IsOcean[next]) continue;
			channel[next] = Math.Max(floor[next], Math.Min(channel[next], MathF.BitDecrement(channel[i])));
		}
		return channel;
	}

	static bool AdjacentToTerminal(Ball ball, int cell, bool[] terminals)
	{
		foreach (int neighbor in ball.CellNeighbors[cell])
			if (terminals[neighbor]) return true;
		return false;
	}

	// 同一片低洼区只保留最低的盆底。若通过浅鞍部能到达更低位置，允许在两者之间疏通。
	static bool[] DeepBasins(Ball ball, float[] height, float[] spill)
	{
		var terminals = new bool[height.Length];
		var seen = new int[height.Length];
		var queue = new int[height.Length];
		for (int i = 0; i < height.Length; i++)
		{
			if (spill[i] - height[i] <= MaximumSpillRiseM || ball.CellNeighbors[i].Any(j => height[j] < height[i]))
				continue;
			int count = 1;
			queue[0] = i;
			seen[i] = i + 1;
			bool lowest = true;
			for (int head = 0; head < count && lowest; head++)
			foreach (int j in ball.CellNeighbors[queue[head]])
			{
				if (seen[j] == i + 1 || height[j] > height[i] + MaximumSpillRiseM) continue;
				if (height[j] < height[i] || (height[j] == height[i] && j < i))
				{
					lowest = false;
					break;
				}
				seen[j] = i + 1;
				queue[count++] = j;
			}
			terminals[i] = lowest;
		}
		return terminals;
	}
}
