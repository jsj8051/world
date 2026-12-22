using Godot;
using World.Data;
using World.Logic;

namespace World.Render;

/// <summary>
/// 球面使用连续地貌，平面导出保留逐格海拔等级。
/// </summary>
public sealed class TerrainMode : MapMode
{

	public TerrainMode(IWorldFactsSource source) : base(WorldMapLayers.Terrain, source) { }


	public override string Name => "地形";

	public override MapLegend LegendAt(MapZoomLevel zoom)
	{
		var rivers = (RiverLayerRule)Layers.RuleFor(MapOverlay.Rivers);
		string summary = rivers.MinorTributaries.At(zoom) > 0 ? "局部地貌与细支流"
			: rivers.RegionalTributaries.At(zoom) > 0 ? "地势起伏与区域河网" : "海陆轮廓与河流干流";
		return new SymbolLegend(summary, [
			new("深海", new Color(0.03f, 0.094f, 0.203f)), new("浅海", new Color(0.06f, 0.31f, 0.46f)),
			new("森林", TerrainSample.Vegetation(BiomeType.TropicalRainforest, 1)),
			new("草原", TerrainSample.Vegetation(BiomeType.TropicalSavanna, 0.4f)),
			new("荒漠", TerrainSample.Vegetation(BiomeType.HotDesert, 0)),
			new("冰雪", TerrainSample.Vegetation(BiomeType.IceCap, 0))]);
	}

	public override Color CellColorAt(int i)
	{
		var cell = Facts.EnvironmentByCell[i];
		return Facts.Surface[i].Kind == SurfaceKind.Lake ? new Color("397da0") : ElevationMode.Field.Scale.ColorAt((int)cell.Elevation);
	}
}
