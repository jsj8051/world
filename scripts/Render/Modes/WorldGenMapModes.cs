using System.Collections.Generic;
using World.Logic;

namespace World.Render;

/// <summary>
/// 世界生成空间的地图模式注册表（地图坞数据源）。
/// 每个模式引用 <see cref="WorldMapLayers"/> 中固定的表面图层与要素图层。
/// 地图坞按本表顺序生成按钮，月份与变体由各模式维护。
/// </summary>
public static class WorldGenMapModes
{
	public static List<MapMode> CreateAll(IWorldFactsSource source) => new()
	{
		// 模式持事实源引用但每次现取 Facts：重新发布会换快照，存旧快照会读到旧场。
		new TerrainMode(source),          // 注册序[0]：初始画面
		new ElevationMode(source),
		new PrecipitationMode(source),
		new TemperatureMode(source),
		new WindMode(source),
		new OceanCurrentMode(source),
		new KoppenMode(source),
	};
}
