using Godot;
using World.Logic;

namespace World.Render;

public sealed class ElevationMode : EnvironmentLevelMode
{
	static readonly LegendKey[] Keys =
	[
		new("海洋", new Color("244464")),
		new("低地", new Color("527a52")),
		new("低海拔", new Color("89a45d")),
		new("中海拔", new Color("d3be76")),
		new("高海拔", new Color("ac7954")),
		new("极高海拔", new Color("f5eee2"))
	];
	internal static readonly ScalarSurfaceRule Field = new(MapSurfaceLayer.Elevation, Level,
		Palette(Keys, false));

	public ElevationMode(IWorldFactsSource source)
		: base(WorldMapLayers.Elevation, source, "陆地按相对海平面的高度分为五级", Keys) { }

	public override string Name => "海拔";
	protected override bool Seasonal => false;
	static int Level(WorldFacts facts, int i, int month)
		=> (int)facts.EnvironmentByCell[i].Elevation;
}
