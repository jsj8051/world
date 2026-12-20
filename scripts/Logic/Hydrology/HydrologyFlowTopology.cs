using System;
using World.H3Grid;

namespace World.Logic;

/// <summary>固定高度表面上的单流向和海洋出口。没有水量或累积状态，可供同轮多个计算只读使用。</summary>
internal sealed class HydrologyFlowTopology
{
	internal float[] ElevationM { get; }
	internal int[] Downstream { get; }
	internal bool[] IsOcean { get; }
	internal int SinkCount { get; }
	internal bool HasUnorderedHeight { get; }

	internal HydrologyFlowTopology(Ball ball, float[] elevationM, float seaLevelM)
	{
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(elevationM);
		int count = ball.CellDirs.Length;
		if (elevationM.Length != count)
			throw new ArgumentException($"海拔数组长度 {elevationM.Length} ≠ 格数 {count}", nameof(elevationM));
		ElevationM = elevationM;
		Downstream = new int[count];
		IsOcean = new bool[count];
		for (int cell = 0; cell < count; cell++)
		{
			HasUnorderedHeight |= float.IsNaN(elevationM[cell]);
			if (elevationM[cell] <= seaLevelM)
			{
				IsOcean[cell] = true;
				Downstream[cell] = -1;
				continue;
			}
			int best = -1;
			float bestHeight = float.PositiveInfinity;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (elevationM[neighbor] >= elevationM[cell]) continue;
				if (elevationM[neighbor] < bestHeight || (elevationM[neighbor] == bestHeight && neighbor < best))
				{
					bestHeight = elevationM[neighbor];
					best = neighbor;
				}
			}
			Downstream[cell] = best;
			if (best < 0) SinkCount++;
		}
	}
}
