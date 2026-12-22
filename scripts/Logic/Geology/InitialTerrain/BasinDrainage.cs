using System;
using System.Linq;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>为静态地表确定内流终点，疏通浅洼。之后所有径流只沿实际河床下降。</summary>
internal static class BasinDrainage
{
	// 单位为地表实际米。超过疏通深度的封闭洼地有独立的内流终点。
	const float MaximumSpillRiseM = 160f;
	// 低地按需额外疏通。仅统计比最低溢流面低 160 m 以上的盆底，浅坡不算深盆。
	// 额外深度不超过常规搜索高度，故原有连通搜索覆盖整个深部。
	const float LowlandSillM = 900f;
	const float MaximumPocketRiseM = 280f;
	const double MaximumPocketAreaKm2 = 60_000;

	internal static float[] Shape(Ball ball, float[] height, float sea, bool shapeInterior = false)
	{
		var spill = BasinSpillSurface.Build(ball, height, sea);
		// 谷底始终低于原溢流面，鞍部高度不变，可沿用同一份溢流面判定内流终点。
		height = ForelandDeposits.Shape(ball, height, spill, sea);
		var terminals = DeepBasins(ball, height, spill, sea);

		// 从海洋和深盆底共同寻找最低出口。内流区无须跨越外围山脊。
		var channel = BasinSpillSurface.Build(ball, height, sea, terminals);
		var downstream = TraceValleyPaths(ball, height, channel, sea);
		// 与选路顺序一致。同一溢流水位内，原地势较低的格先确定河床下限。
		int[] order = Enumerable.Range(0, height.Length).Where(i => height[i] > sea)
			.OrderBy(i => channel[i]).ThenBy(i => height[i]).ToArray();
		var floor = new float[height.Length];
		foreach (int i in order)
		{
			int next = downstream[i];
			// 固定海岸及深盆底部。其余河床必须高于下游可挖到的最低高度。
			if (next < 0 || height[next] <= sea || AdjacentToTerminal(ball, i, terminals))
				floor[i] = height[i];
			else
			{
				float cut = 0.5f * (channel[i] - sea <= LowlandSillM ? MaximumPocketRiseM : MaximumSpillRiseM);
				floor[i] = Math.Max(height[i] - cut, MathF.BitIncrement(floor[next]));
			}
		}
		// 从上游向下游传递河床上限。浅洼优先分摊到谷底抬升与鞍部下切，
		// 汇合处满足所有支流的限制，避免在填洼面上有水而真实地图上逆坡。
		for (int k = order.Length - 1; k >= 0; k--)
		{
			int i = order[k];
			float rise = channel[i] - height[i];
			if (rise > 0) channel[i] = Math.Max(floor[i], height[i] + 0.5f * rise);
			int next = downstream[i];
			if (next < 0 || height[next] <= sea) continue;
			channel[next] = Math.Max(floor[next], Math.Min(channel[next], MathF.BitDecrement(channel[i])));
		}
		ShapeBasinFloors(ball, channel, terminals, sea);
		if (shapeInterior)
		{
			MountainBasin.WidenFloors(ball, channel, terminals, sea);
			InteriorRelief.Shape(ball, channel, sea, terminals);
		}
		return channel;
	}

	// 只展宽已经保留的盆底。低缓岸坡贴近盆底，山壁和鞍部保持原高程。
	static void ShapeBasinFloors(Ball ball, float[] height, bool[] terminals, float sea)
	{
		const float marginM = 70;
		for (int bottom = 0; bottom < height.Length; bottom++)
		{
			if (!terminals[bottom]) continue;
			foreach (int cell in ball.CellNeighbors[bottom])
			{
				float rise = height[cell] - height[bottom];
				if (rise <= 0 || rise >= marginM || terminals[cell]) continue;
				if (ball.CellNeighbors[cell].Any(j => height[j] <= sea || height[j] < height[bottom])) continue;
				float depth = rise * 0.85f * (1 - rise / marginM);
				height[cell] = Math.Max(MathF.BitIncrement(height[bottom]), height[cell] - depth);
			}
		}
	}

	// 填洼面的微小坡降只指向最近出口。优先沿原有低谷走，避免宽盆地内的支流按网格方向平行排列。
	// 每步都降低溢流水位，或在同一水位降低原高程，因此临时路径不能成环。
	static int[] TraceValleyPaths(Ball ball, float[] height, float[] channel, float sea)
	{
		var downstream = new int[height.Length];
		for (int i = 0; i < height.Length; i++)
		{
			int next = channel[i] <= sea ? -1 : GridConnectivity.LowestDownhillNeighbor(ball, channel, i);
			if (next >= 0 && channel[i] > height[i])
			{
				foreach (int j in ball.CellNeighbors[i])
				{
					bool downhill = channel[j] < channel[i] || (channel[j] == channel[i] && height[j] < height[i]);
					if (downhill && height[j] < height[next]) next = j;
				}
			}
			downstream[i] = next;
		}
		return downstream;
	}

	static bool AdjacentToTerminal(Ball ball, int cell, bool[] terminals)
	{
		foreach (int neighbor in ball.CellNeighbors[cell])
			if (terminals[neighbor]) return true;
		return false;
	}

	// 同一片低洼区只保留最低的盆底。若通过浅鞍部能到达更低位置，允许在两者之间疏通。
	static bool[] DeepBasins(Ball ball, float[] height, float[] spill, float sea)
	{
		var terminals = new bool[height.Length];
		var seen = new int[height.Length];
		var queue = new int[height.Length];
		var area = ball.ExactCellAreasKm2;
		for (int i = 0; i < height.Length; i++)
		{
			if (spill[i] - height[i] <= MaximumSpillRiseM || ball.CellNeighbors[i].Any(j => height[j] < height[i]))
				continue;
			int count = 1;
			queue[0] = i;
			seen[i] = i + 1;
			bool lowest = true;
			double deepArea = area[i];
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
				if (spill[i] - height[j] > MaximumSpillRiseM) deepArea += area[j];
				queue[count++] = j;
			}
			if (!lowest) continue;
			terminals[i] = spill[i] - sea > LowlandSillM || spill[i] - height[i] > MaximumPocketRiseM
				|| deepArea > MaximumPocketAreaKm2;
		}
		return terminals;
	}
}
