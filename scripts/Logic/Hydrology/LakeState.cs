using System;
using World.Utils;

namespace World.Logic;

/// <summary>按流域索引湖泊。没有湖泊的流域使用 -1。</summary>
public sealed class LakeState
{
	internal LakeState() { }

	/// <summary>湖泊数。</summary>
	public int LakeCount => BasinIdOf.Length;
	/// <summary>每格归属与最终排水流域共用编号。</summary>
	public ReadOnlyColumn<int> DepressionIdOf { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>每座湖泊所属的流域编号。</summary>
	public ReadOnlyColumn<int> BasinIdOf { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>流域 → 湖下标（−1 表示该流域无湖）。</summary>
	public ReadOnlyColumn<int> LakeOfBasin { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>水面高程（m）。</summary>
	public ReadOnlyColumn<float> SurfaceElevationM { get; internal init; } = ReadOnlyColumn<float>.Empty;
	/// <summary>湖面面积（km²；按所用格面积口径汇总淹没格）。</summary>
	public ReadOnlyColumn<double> AreaKm2 { get; internal init; } = ReadOnlyColumn<double>.Empty;
	/// <summary>蓄水量（km³），按各格水深与面积计算。</summary>
	public ReadOnlyColumn<double> VolumeKm3 { get; internal init; } = ReadOnlyColumn<double>.Empty;
	/// <summary>最低鞍部高程（m），取跨流域边两端较高值的最小值。无外邻时保存 NaN。</summary>
	public ReadOnlyColumn<float> SpillElevationM { get; internal init; } = ReadOnlyColumn<float>.Empty;
	/// <summary>溢出点格（溢出事实独立：未溢出 = −1；只有水位达到 rim 才存在出口）。</summary>
	public ReadOnlyColumn<int> OutletCell { get; internal init; } = ReadOnlyColumn<int>.Empty;

	/// <summary>使用排水流域编号，每个流域的 −1 表示无湖。</summary>
	internal static LakeState WithoutLakes(BasinGraph basins)
	{
		var lakeOfBasin = new int[basins.BasinCount];
		Array.Fill(lakeOfBasin, -1);
		return new LakeState { DepressionIdOf = basins.BasinId, LakeOfBasin = ReadOnlyColumn.Own(lakeOfBasin) };
	}
}
