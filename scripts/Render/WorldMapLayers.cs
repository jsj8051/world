using System.Collections.Generic;

namespace World.Render;

/// <summary>固定的地图模式图层表。图层定义共享，实际绘制节点归各查看器独立持有。</summary>
public static class WorldMapLayers
{
	// 强度按远、中、近排列。未指定的整层强度为 1，过渡时长沿用 WorldView。
	internal static readonly TerrainSurfaceRule LandAndWater = new()
	{
		Coast = new(0, 1, 1),
		Relief = new(0, 1, 1),
		Vegetation = new(0, 1, 1),
		RegionalTexture = new(0, 1, 1),
		LocalTexture = new(0, 0, 1)
	};

	static readonly FlowLayerRule Currents = new(MapOverlay.OceanCurrent)
	{
		DrawOrder = 10,
		Density = new(0.35f, 0.65f, 1f),
		MinimumArcRadians = new(0.18f, 0.08f, 0f)
	};
	static readonly FlowLayerRule WindLines = new(MapOverlay.Wind)
	{
		DrawOrder = 20,
		Density = new(0.25f, 0.55f, 1f)
	};
	static readonly RiverLayerRule NaturalRivers = new()
	{
		DrawOrder = 30,
		NaturalBanks = true,
		MainChannels = new(1, 1, 1),
		RegionalTributaries = new(0, 1, 1),
		MinorTributaries = new(0, 0, 1)
	};

	public static readonly MapModeLayers Terrain = new(LandAndWater, NaturalRivers);
	public static readonly MapModeLayers Elevation = new(ElevationMode.Field);
	public static readonly MapModeLayers Precipitation = new(PrecipitationMode.Field);
	public static readonly MapModeLayers Temperature = new(TemperatureMode.Field);
	public static readonly MapModeLayers Koppen = new(MapSurfaceLayer.Koppen);
	public static readonly MapModeLayers Wind = new(MapSurfaceLayer.LandAndSea, WindLines);
	public static readonly MapModeLayers OceanCurrent = new(MapSurfaceLayer.LandAndSea, Currents);

	public static IReadOnlyList<IMapLayer> CreateNatural()
	{
		var workspaces = new FlowWorkspaceCache();
		return new IMapLayer[]
		{
			new CellBorderOverlay { Name = "CellBorders", Visible = false },
			new ContourOverlay { Name = "Contours", Visible = false },
			new RiverLineOverlay { Name = "RiverLines", Visible = false },
			new WindFlowOverlay(workspaces) { Name = "WindFlow", Visible = false },
			new CurrentFlowOverlay(workspaces) { Name = "CurrentFlow", Visible = false },
		};
	}
}
