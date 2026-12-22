using System;
using World.Utils;
using World.Utils.H3;

namespace World.H3Grid;

/// <summary>H3 球壳尺度。平均面积估计采样距离，逐格精确面积用于水量和地表积分。</summary>
public readonly struct SpatialScale
{
	const double NeighborCenterRatio = 1.78;
	const double TotalAreaKm2 = 4.0 * Math.PI * CoordUtil.EarthRadiusKm * CoordUtil.EarthRadiusKm;

	public double CellAreaKm2 { get; }
	public double NeighborCenterKm { get; }

	SpatialScale(int cellCount)
	{
		if (cellCount <= 0) throw new ArgumentOutOfRangeException(nameof(cellCount));
		CellAreaKm2 = TotalAreaKm2 / cellCount;
		double edgeKm = Math.Sqrt(2.0 * CellAreaKm2 / (3.0 * Math.Sqrt(3.0)));
		NeighborCenterKm = edgeKm * NeighborCenterRatio;
	}

	public static SpatialScale Of(Ball ball)
	{
		ArgumentNullException.ThrowIfNull(ball);
		return new SpatialScale(ball.CellIds.Length);
	}

	public static double ExactCellAreaKm2(ulong cell) => H3.CellAreaKm2(cell);

	/// <summary>两格单位方向间的大圆距离，支持跨越日期变更线。</summary>
	public static double DistanceKm(Godot.Vector3 unitA, Godot.Vector3 unitB)
	{
		var first = CoordUtil.SphereToLatLng(unitA);
		var second = CoordUtil.SphereToLatLng(unitB);
		double sinLat = Math.Sin((second.Lat - first.Lat) / 2);
		double sinLng = Math.Sin((second.Lng - first.Lng) / 2);
		double a = sinLat * sinLat + Math.Cos(first.Lat) * Math.Cos(second.Lat) * sinLng * sinLng;
		return 2.0 * CoordUtil.EarthRadiusKm * Math.Asin(Math.Min(1.0, Math.Sqrt(a)));
	}
}
