namespace World.Data;

/// <summary>静态世界采用的气候方案。与陆地轮廓选项独立。</summary>
public enum StaticClimateStyle
{
	/// <summary>使用配置的气候参数，按面积分配水汽。</summary>
	Standard,
	/// <summary>减弱纬向均温化，按月风、山地和海洋来向分配有限水汽。</summary>
	TerrainDriven,
}
