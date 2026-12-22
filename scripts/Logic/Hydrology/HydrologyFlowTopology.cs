using System;
using System.Linq;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>固定高度表面上的单流向和海洋出口。没有水量或累积状态，可供同轮多个计算只读使用。</summary>
internal sealed class HydrologyFlowTopology
{
	readonly float[] _elevationM;
	internal ReadOnlySpan<float> ElevationM => _elevationM;
	internal ReadOnlyColumn<int> Downstream { get; }
	internal ReadOnlyColumn<bool> IsOcean { get; }
	internal ReadOnlyColumn<int> LandUpstreamFirst { get; }
	// 自然低点在选路前统计。最终内流终点按调整后的实际下游统计。
	internal int DepressionCount { get; }
	internal int SinkCount { get; }

	internal HydrologyFlowTopology(Ball ball, float[] elevationM, float seaLevelM, HydrologyFlowTopology valleys = null,
		bool connectValleys = false)
	{
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(elevationM);
		int count = ball.CellDirs.Length;
		if (elevationM.Length != count)
			throw new ArgumentException($"海拔数组长度 {elevationM.Length} ≠ 格数 {count}", nameof(elevationM));
		_elevationM = elevationM = (float[])elevationM.Clone();
		var next = new int[count];
		var ocean = new bool[count];
		for (int cell = 0; cell < count; cell++)
		{
			if (elevationM[cell] <= seaLevelM)
			{
				ocean[cell] = true;
				next[cell] = -1;
				continue;
			}
			// 已选定的内陆河段仍有严格下坡的邻格，既无需重选下游，也不可能是自然低点。
			int previous = valleys?.Downstream[cell] ?? -1;
			if (previous >= 0 && !valleys.IsOcean[previous])
			{
				if (elevationM[previous] >= elevationM[cell])
					throw new InvalidOperationException("刻谷后河床必须严格下降");
				next[cell] = previous;
				continue;
			}

			int best = GridConnectivity.LowestDownhillNeighbor(ball, elevationM, cell);
			// 内流终点可能因邻格刻谷而失去自然低点属性，但原汇流链仍在此终止。
			if (best < 0) DepressionCount++;
			bool keepSink = valleys != null && !valleys.IsOcean[cell] && previous < 0;
			next[cell] = keepSink ? -1 : best;
			if (next[cell] < 0) SinkCount++;
		}
		var order = Enumerable.Range(0, count).Where(cell => !ocean[cell])
			.OrderByDescending(cell => elevationM[cell]).ToArray();
		if (connectValleys)
			ValleyConfluence.Connect(ball, elevationM, next, ocean, order, seaLevelM,
				AccumulateArea(ball, next, ocean, order));
		Downstream = ReadOnlyColumn.Own(next);
		IsOcean = ReadOnlyColumn.Own(ocean);
		LandUpstreamFirst = ReadOnlyColumn.Own(order);
	}

	internal double[] UpstreamArea(Ball grid) =>
		AccumulateArea(grid, Downstream.AsSpan(), IsOcean.AsSpan(), LandUpstreamFirst.AsSpan());

	// 不含本格。汇流点调整前后分别计算，后者供重复刻谷和沉积使用。
	static double[] AccumulateArea(Ball grid, ReadOnlySpan<int> next, ReadOnlySpan<bool> ocean, ReadOnlySpan<int> order)
	{
		var area = grid.ExactCellAreasKm2;
		var upstream = new double[area.Length];
		foreach (int cell in order)
		{
			int target = next[cell];
			if (target >= 0 && !ocean[target]) upstream[target] += upstream[cell] + area[cell];
		}
		return upstream;
	}
}
