using Godot;
using World.Logic;

namespace World.Render;

/// <summary>以固定海陆颜色衬托专题图层。同一快照切换图层时复用海陆纹理。</summary>
public abstract class LandAndSeaMode(MapModeLayers layers, IWorldFactsSource source) : MapMode(layers, source)
{
	protected static readonly Color LandColor = new(0.66f, 0.70f, 0.66f);
	protected static readonly Color SeaColor = new(0.09f, 0.21f, 0.30f);

	public sealed override Color CellColorAt(int i) => Facts.FinalLand[i] ? LandColor : SeaColor;

	internal sealed override bool CanReuseCellColorsFrom(MapMode displayed)
		=> displayed is LandAndSeaMode && Facts != null && ReferenceEquals(Facts, displayed.Facts);
}
