namespace World.Data;

/// <summary>
/// 分别指定渲染空间与物理空间的半径。
/// </summary>
public static class PlanetGeometry
{
	/// <summary>生产球半径（单位尺度，非 km）= 世界几何的尺度因子（取 2.0）：格几何（顶点 / 格心 / 高亮环）按它铺。</summary>
	public const float ProductionRadius = 2.0f;
	/// <summary>世界地图使用的物理半径，单位为千米。</summary>
	public const float PhysicalRadiusKm = World.Utils.CoordUtil.EarthRadiusKm;
}
