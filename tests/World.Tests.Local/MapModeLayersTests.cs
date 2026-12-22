using Godot;
using System;
using System.Linq;
using World.Render;

namespace World.Tests;

internal static class MapModeLayersTests
{
    sealed class RegionalMode(MapModeLayers layers) : MapMode(layers)
    {
        public override string Name => "区域";
        public override Color CellColorAt(int i) => default;
    }

    internal static void FixedComposition()
    {
        var modes = WorldGenMapModes.CreateAll(null);
        Program.True(modes.Count == 7, "新增地图模式后应明确其图层清单");
        Check<KoppenMode>(MapSurfaceLayer.Koppen);
        Check<TerrainMode>(MapSurfaceLayer.Terrain, MapOverlay.Rivers);
        Check<ElevationMode>(MapSurfaceLayer.Elevation);
        Check<PrecipitationMode>(MapSurfaceLayer.Precipitation);
        Check<TemperatureMode>(MapSurfaceLayer.Temperature);
        Check<WindMode>(MapSurfaceLayer.LandAndSea, MapOverlay.Wind);
        Check<OceanCurrentMode>(MapSurfaceLayer.LandAndSea, MapOverlay.OceanCurrent);

        void Check<T>(MapSurfaceLayer surface, params MapOverlay[] expected) where T : MapMode
        {
            var mode = modes.OfType<T>().Single();
            Program.True(mode.Layers.Surface == surface &&
                mode.Layers.Overlays.Select(rule => rule.Layer).SequenceEqual(expected), mode.Name + "图层声明错误");
            foreach (var zoom in Enum.GetValues<MapZoomLevel>())
            foreach (var layer in Enum.GetValues<MapOverlay>())
            {
                bool hiddenAtDistance = zoom == MapZoomLevel.Far && layer == MapOverlay.Contours;
                bool visible = expected.Contains(layer) && !hiddenAtDistance;
                Program.True(mode.Shows(layer, zoom) == visible, $"{mode.Name} / {zoom} / {layer}");
            }
        }
    }

    internal static void ValidatesSettings()
    {
        Program.Throws(() => new ContourLayerRule(0, 5, 2, 1), "等值线间隔必须为正");
        Program.Throws(() => new ContourLayerRule(1000, 1, 2, 1), "细线必须等分主线间隔");
        Program.Throws(() => new MapModeLayers(MapSurfaceLayer.LandAndSea, new ContourLayerRule(1, 5, 2, 1)),
            "离散格面不能作为连续等值线的数据源");
        Program.Throws(() => new ScalarScale(1, 1),
            "标量值域不能为空");
        Program.Throws(() => new MapZoomStrength(float.NaN, 0, 1), "拒绝无效强度");
        Program.Throws(() => new MapZoomStrength(1, -0.1f, 0), "拒绝负强度");
        Program.Throws(() => new MapZoomStrength(0, 1, 1.1f), "拒绝超过 1 的强度");
        Program.Throws(() => new MapOverlayRule(MapOverlay.Wind) { TransitionSeconds = -1 }, "拒绝负时长");
        Program.Throws(() => new TerrainSurfaceRule { TransitionSeconds = double.PositiveInfinity }, "拒绝无限时长");
        Program.Throws(() => new MapModeLayers(MapSurfaceLayer.LandAndSea,
            new MapOverlayRule(MapOverlay.Wind) { DrawOrder = 128 }), "绘制优先级越界");
    }

    internal static void RiverDetailByZoom()
    {
        var rivers = (RiverLayerRule)WorldMapLayers.Terrain.RuleFor(MapOverlay.Rivers);
        var approaching = new MapZoomBlend(0.5f, 0.5f, 0);
        var close = new MapZoomBlend(0, 0.5f, 0.5f);
        Program.True(rivers.MainChannels.Sample(approaching) == 1 && rivers.MainChannels.Sample(close) == 1,
            "缩放过程中主干河道必须始终可见");
        Program.True(rivers.RegionalTributaries.Sample(approaching) == 0.5f && rivers.MinorTributaries.Sample(approaching) == 0,
            "从远景进入中景时仅淡入区域支流");
        Program.True(rivers.RegionalTributaries.Sample(close) == 1 && rivers.MinorTributaries.Sample(close) == 0.5f,
            "进入近景时保留大支流并淡入小支流");
    }

    internal static void VisibilityRules()
    {
        var ocean = new OceanCurrentMode(null);
        Program.True(ocean.ParameterOptions == null && ocean.VariantOptions == null,
            "洋流的冷暖、强度和方向应同时可见");

        var near = new MapOverlayRule(MapOverlay.Villages, (_, zoom) => zoom == MapZoomLevel.Near);
        var input = new[] { near };
        var regional = new RegionalMode(new MapModeLayers(MapSurfaceLayer.Elevation, input));
        input[0] = new MapOverlayRule(MapOverlay.Wind);
        Program.True(regional.Shows(MapOverlay.Villages, MapZoomLevel.Near) &&
            !regional.Shows(MapOverlay.Villages, MapZoomLevel.Far) &&
            !regional.Shows(MapOverlay.Wind, MapZoomLevel.Near), "输入数组的修改不得改变已定义的模式");
        Program.Throws(() => new MapModeLayers(MapSurfaceLayer.Elevation, near, near), "同一图层不应重复登记");
    }
}
