using System;
using Godot;
using World.Data;
using World.Logic;

namespace World.Render;

/// <summary>同一气候大类使用相近色相，格子卡列出细分类编号。</summary>
public sealed class KoppenMode : MapMode
{
	public KoppenMode(IWorldFactsSource source) : base(WorldMapLayers.Koppen, source) { }
	public override string Name => "柯本气候";
	public override MapLegend LegendAt(MapZoomLevel zoom) => new SymbolLegend("按冷暖、干湿与季节分区", [
		new("A 热带", Tint(BiomeType.TropicalMonsoon)), new("B 干旱", Tint(BiomeType.HotDesert)),
		new("C 温带", Tint(BiomeType.Oceanic)), new("D 大陆性", Tint(BiomeType.ContinentalWarm)),
		new("E 极地", Tint(BiomeType.IceCap))]);

	public override Color CellColorAt(int i) => Facts.Surface[i].Kind switch
	{
		SurfaceKind.Lake => new Color("407eac"),
		SurfaceKind.Ocean => new Color("17384f"),
		_ => Tint(Facts.EnvironmentByCell[i].Koppen.Value)
	};

	static Color Tint(BiomeType biome) => biome switch
	{
		BiomeType.TropicalRainforest => new("00604b"), BiomeType.TropicalMonsoon => new("05977a"),
		BiomeType.TropicalSavanna => new("80c578"), BiomeType.HotDesert => new("d98548"),
		BiomeType.ColdDesertKoppen => new("c09b79"), BiomeType.HotSteppe => new("eec970"),
		BiomeType.ColdSteppe => new("d3c799"), BiomeType.HumidSubtropical => new("82a944"),
		BiomeType.Oceanic => new("6dbca2"), BiomeType.MonsoonSubtropical => new("4d9239"),
		BiomeType.MediterraneanHot => new("c1c543"), BiomeType.MediterraneanCool => new("97c38d"),
		BiomeType.ContinentalHot => new("9292cc"), BiomeType.ContinentalWarm => new("768fe0"),
		BiomeType.Subarctic => new("655595"), BiomeType.ContinentalDry => new("a270b0"),
		BiomeType.Tundra => new("b9d1dd"), BiomeType.IceCap => new("eefaff"),
		_ => throw new ArgumentOutOfRangeException(nameof(biome))
	};
}
