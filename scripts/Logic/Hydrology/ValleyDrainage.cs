using System;
using World.H3Grid;

namespace World.Logic;

/// <summary>刻谷前的只读排水关系。各列按同一球网格格序排列，汇水面积不含本格和海格。</summary>
internal readonly ref struct ValleyDrainage
{
	internal Ball Grid { get; }
	internal float SeaLevelM { get; }
	internal ReadOnlySpan<float> ElevationM { get; }
	internal ReadOnlySpan<int> Downstream { get; }
	internal ReadOnlySpan<bool> IsOcean { get; }
	internal ReadOnlySpan<int> LandUpstreamFirst { get; }
	internal ReadOnlySpan<double> UpstreamAreaKm2 { get; }

	internal ValleyDrainage(Ball grid, float seaLevelM, ReadOnlySpan<float> elevationM,
		ReadOnlySpan<int> downstream, ReadOnlySpan<bool> isOcean, ReadOnlySpan<int> landUpstreamFirst,
		ReadOnlySpan<double> upstreamAreaKm2)
	{
		Grid = grid;
		SeaLevelM = seaLevelM;
		ElevationM = elevationM;
		Downstream = downstream;
		IsOcean = isOcean;
		LandUpstreamFirst = landUpstreamFirst;
		UpstreamAreaKm2 = upstreamAreaKm2;
	}
}
