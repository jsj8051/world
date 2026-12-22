using Godot;
using World.Logic;

namespace World.Render;

public sealed class PrecipitationMode : EnvironmentLevelMode
{
	static readonly LegendKey[] Keys =
	[
		new("极少", new Color("ba7139")),
		new("稀少", new Color("e1a955")),
		new("偏少", new Color("e4da84")),
		new("适中", new Color("8cbd77")),
		new("充沛", new Color("33a591")),
		new("丰沛", new Color("237cb2")),
		new("极多", new Color("28397b"))
	];
	internal static readonly ScalarSurfaceRule Field = new(MapSurfaceLayer.Precipitation, Level,
		Palette(Keys), UseLandMask: true);

	public PrecipitationMode(IWorldFactsSource source)
		: base(WorldMapLayers.Precipitation, source, "从极少到极多，按当地干湿季变化", Keys) { }

	public override string Name => "降水";
	static int Level(WorldFacts facts, int i, int month)
		=> (int)facts.Rules.RainfallAt(facts.EnvironmentByCell[i], month, facts.Ball.CellDirs[i].Y >= 0);
}
