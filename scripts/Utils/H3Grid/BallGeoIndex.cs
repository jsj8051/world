using System;
using Godot;                 // 仅 Vector3 结构体（纯值类型）；测试宿主可用
using World.Utils.H3;

using World.Utils;

namespace World.H3Grid;

/// <summary>
/// 逐格经纬度只读索引（<c>Ball.CellDirs</c> 的纯函数缓存，与 <c>ball.CellIds</c> 逐位对齐）。
/// 唯一事实源仍是 <c>Ball.CellDirs</c>，故不会与 <c>Ball</c> 失同步。
/// </summary>
public sealed class BallGeoIndex
{
	/// <summary>逐格纬度（弧度）。</summary>
	public ReadOnlyColumn<float> LatRad { get; }
	/// <summary>逐格经度（弧度）。</summary>
	public ReadOnlyColumn<float> LngRad { get; }
	/// <summary>逐格纬度（度；= LatRad × 180/π，勿与弧度混用）。</summary>
	public ReadOnlyColumn<float> LatDeg { get; }
	/// <summary>逐格经度（度；= LngRad × 180/π，勿与弧度混用）。</summary>
	public ReadOnlyColumn<float> LngDeg { get; }
	/// <summary>格数（= <c>ball.CellIds.Length</c>）。</summary>
	public int Count { get; }

	/// <summary>由 <see cref="Ball"/> 建立索引（构造期一次算好，之后只读）。</summary>
	public BallGeoIndex(Ball ball)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		var dirs = ball.CellDirs;
		Count = dirs.Length;
		var latRad = new float[Count];
		var lngRad = new float[Count];
		var latDeg = new float[Count];
		var lngDeg = new float[Count];
		const float radToDeg = 180f / MathF.PI;
		for (int i = 0; i < Count; i++)
		{
			// H3 官方球面约定（CoordUtil.LatLngToSphere 的逆）：Y = sin(lat)，atan2(Z, X) = lng。
			float lat = MathF.Asin(Math.Clamp(dirs[i].Y, -1f, 1f));
			float lng = MathF.Atan2(dirs[i].Z, dirs[i].X);
			latRad[i] = lat;
			lngRad[i] = lng;
			latDeg[i] = lat * radToDeg;
			lngDeg[i] = lng * radToDeg;
		}
		LatRad = ReadOnlyColumn.Own(latRad);
		LngRad = ReadOnlyColumn.Own(lngRad);
		LatDeg = ReadOnlyColumn.Own(latDeg);
		LngDeg = ReadOnlyColumn.Own(lngDeg);
	}

	/// <summary>球面单位方向 → 本 res 格下标（拾取/任意点查询的格粒度换算）。</summary>
	public static int CellAt(Ball ball, Vector3 unitDir)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		float lat = MathF.Asin(Math.Clamp(unitDir.Y, -1f, 1f));
		float lng = MathF.Atan2(unitDir.Z, unitDir.X);
		return ball.CellIndexOf(H3.LatLngToCell(new LatLng(lat, lng), ball.Res));
	}
}
