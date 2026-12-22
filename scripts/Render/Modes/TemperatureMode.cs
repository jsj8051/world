using Godot;
using World.Logic;

namespace World.Render;

public sealed class TemperatureMode : EnvironmentLevelMode
{
	static readonly LegendKey[] Keys =
	[
		new("极寒", new Color("16246e")),
		new("寒冷", new Color("356bb7")),
		new("凉爽", new Color("52b8c5")),
		new("温和", new Color("6db682")),
		new("温暖", new Color("e2d360")),
		new("炎热", new Color("f58837")),
		new("极热", new Color("bf2a24"))
	];
	internal static readonly ScalarSurfaceRule Field = new(MapSurfaceLayer.Temperature, Level,
		Palette(Keys), UseLandMask: true);

	public TemperatureMode(IWorldFactsSource source)
		: base(WorldMapLayers.Temperature, source, "从极寒到极热，按当地季节变化", Keys) { }

	public override string Name => "温度";
	static int Level(WorldFacts facts, int i, int month)
		=> (int)facts.Rules.TemperatureAt(facts.EnvironmentByCell[i], month, facts.Ball.CellDirs[i].Y >= 0);
}
