using World.Logic;

namespace World.Render;

/// <summary>以一组动态流线同时显示洋流的冷暖、方向和相对强度。</summary>
public sealed class OceanCurrentMode(IWorldFactsSource source) : LandAndSeaMode(WorldMapLayers.OceanCurrent, source)
{
	public override string Name => "洋流";

	public override MapLegend LegendAt(MapZoomLevel zoom)
	{
		// 三维流线材质输出线性颜色，画布上的色样使用 sRGB。
		static Godot.Color Tint(float warmth) => CurrentLineBuilder.StyleAt(warmth, 1).Color.LinearToSrgb();
		return new SymbolLegend("箭头表示流向，同一视距下强流更密", [
			new("寒流", Tint(-1), LegendMark.Arrow),
			new("中性", Tint(0), LegendMark.Arrow),
			new("暖流", Tint(1), LegendMark.Arrow),
			new("弱流", Tint(0), LegendMark.SparseFlow),
			new("强流", Tint(0), LegendMark.DenseFlow)]);
	}
}
