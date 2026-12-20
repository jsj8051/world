using System;
using System.Collections.Generic;
using Godot;

namespace World.Data;

/// <summary>变形地表回溯到同一份基底的位移。零方向表示新生或来源中断，下轮按本地基底处理。</summary>
internal sealed class BasementReference(long round, PlateElevationState elevations, Vector3[] origins, int[] owners,
	float[] heights, double maximumTravel)
{
	internal long Round { get; } = round;
	internal PlateElevationState Elevations { get; } = elevations;
	internal IReadOnlyList<Vector3> Origins { get; } = Array.AsReadOnly((Vector3[])origins.Clone());
	internal IReadOnlyList<int> Owners { get; } = Array.AsReadOnly((int[])owners.Clone());
	internal IReadOnlyList<float> Heights { get; } = Array.AsReadOnly((float[])heights.Clone());
	internal double MaximumTravel { get; } = maximumTravel;
}
