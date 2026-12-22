using System;
using Godot;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>气候分区和环流共用的球面格网视图。纬度换算保留存档重建风场的运算顺序。</summary>
internal sealed class ClimateGrid(Ball ball, ReadOnlyColumn<bool> land)
{
	internal void ValidateTerrain(TerrainFacts terrain)
	{
		if (terrain.Grid != ball || terrain.FinalLand != land)
			throw new ArgumentException("气候网格或海陆掩码与地形来源不一致", nameof(terrain));
	}

	public Ball Ball => ball;
	public ReadOnlyColumn<Vector3> Dirs => ball.CellDirs;
	public ReadOnlyColumn<bool> Land => land;
	public int Count => Dirs.Length;
	public double NeighborKm { get; } = SpatialScale.Of(ball).NeighborCenterKm;
	public float LatDeg(int i) => ball.Geo.LatRad[i] * 180f / MathF.PI;
	public CoarseLayer RegionalLayer() => CoarseLayer.ForClimate(ball);
}
