using Godot;
using World.Logic;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class MapZoomTransitionTests
{
    sealed class RegionalMode() : MapMode(new MapModeLayers(MapSurfaceLayer.Elevation,
        new MapOverlayRule(MapOverlay.Wind, static (_, level) => level == MapZoomLevel.Medium)))
    {
        public override string Name => "区域";
        public override Color CellColorAt(int i) => default;
    }

    sealed class TestMode(MapModeLayers layers) : MapMode(layers)
    {
        public override string Name => "专题";
        public override Color CellColorAt(int i) => default;
    }

    sealed class AsyncLayer : IMapZoomBlendLayer, IMapLayerOpacity, IMapLayerOrder, IPreparedMapLayer
    {
        public MapOverlay Overlay => MapOverlay.Wind;
        internal bool Ready;
        internal int Contexts;
        internal bool Enabled;
        internal float Opacity;
        internal int DrawOrder;
        internal MapZoomBlend Blend;
        public void SetDrawOrder(int order) => DrawOrder = order;
        public void SetZoomBlend(MapZoomBlend blend) => Blend = blend;
        public void SetContext(WorldFacts facts, MapMode mode, bool enabled)
        {
            Contexts++;
            Enabled = enabled;
        }
        public void SetOpacity(float opacity) => Opacity = opacity;
        public bool FinishPreparation(TimeBudget budget) => !Enabled || Ready;
        public void CancelPreparation() { }
        public void UpdateCamera(Camera3D camera) { }
        public void ReleaseResources() { }
    }

    internal static void ContinuousWeights()
    {
        var far = MapZoomBlend.At(MapZoomLevel.Far);
        var medium = MapZoomBlend.At(MapZoomLevel.Medium);
        var near = MapZoomBlend.At(MapZoomLevel.Near);
        var blend = new SmoothTransition<MapZoomBlend>(far, MapZoomBlend.Interpolate);
        blend.Retarget(near);
        Program.True(!blend.Advance(0, 1) && !blend.Advance(double.NaN, 1), "无效时间不应改变视距");
        blend.Advance(0.25, 1);
        Program.True(blend.Value.Near > 0 && blend.Value.Near < 0.25f, "起步应平滑");
        blend.Retarget(near);
        blend.Advance(0.25, 1);
        var midpoint = new MapZoomBlend(0.5f, 0, 0.5f);
        Program.True(blend.Value == midpoint && blend.Value.Sample(2, 10, 6) == 4, "远近直达不引入中景");
        blend.Retarget(medium);
        Program.True(blend.Value == midpoint, "换向不跳变");
        blend.Advance(0.5, 1);
        Program.True(blend.Value == new MapZoomBlend(0.25f, 0.5f, 0.25f), "从实际画面转向新档位");
        blend.Advance(2, 1);
        Program.True(blend.Value == medium && !blend.Advance(1, 1), "过渡结束后不重复更新");
        blend.Retarget(far);
        Program.True(blend.Advance(0, 0) && blend.Value == far, "时长为零直接切换");
    }

    internal static void PerModeSettings()
    {
        var wind = new MapOverlayRule(MapOverlay.Wind)
        {
            Opacity = new(0.25f, 0.5f, 1),
            DrawOrder = 16,
            TransitionSeconds = 2
        };
        var first = new TestMode(new MapModeLayers(MapSurfaceLayer.Temperature, wind,
            new MapOverlayRule(MapOverlay.Rivers) { DrawOrder = 3 }));
        var second = new TestMode(new MapModeLayers(MapSurfaceLayer.LandAndSea,
            wind with { Opacity = new(0, 1, 0.25f), DrawOrder = 8, TransitionSeconds = 0 }));
        var layer = new AsyncLayer { Ready = true };
        var binding = new MapLayerBinding(layer);
        binding.Bind(first, MapZoomLevel.Far);
        Program.True(first.Layers.Overlays[0].Layer == MapOverlay.Rivers && layer.DrawOrder == 16 &&
            layer.Opacity == 0.25f, "初始配置按绘制顺序和远景强度生效");
        binding.ChangeZoom(MapZoomLevel.Near);
        binding.FinishPreparation(default, 1, 0.25);
        Program.True(layer.Opacity == 0.625f && layer.Blend.Near == 0.5f && layer.Contexts == 1,
            "局部时长同时控制材质和整层强度，调整强度不重建图层");
        binding.Bind(second, MapZoomLevel.Near);
        Program.True(layer.Opacity == 0.25f && layer.DrawOrder == 8 && layer.Blend.Near == 1,
            "切换模式应清除旧配置和过渡进度");
        binding.ChangeZoom(MapZoomLevel.Far);
        binding.FinishPreparation(default, 0, 0.25);
        Program.True(!layer.Enabled && layer.Opacity == 0 && !second.Shows(MapOverlay.Wind, MapZoomLevel.Far),
            "零强度停用，零时长即时切换");
        binding.Bind(first, MapZoomLevel.Medium);
        Program.True(layer.Opacity == 0.5f && layer.DrawOrder == 16, "返回原模式时配置未受污染");
    }

    internal static void DelayedLayerAndReversal()
    {
        var layer = new AsyncLayer();
        var binding = new MapLayerBinding(layer);
        var mode = new RegionalMode();
        binding.Bind(mode, MapZoomLevel.Far);
        binding.ChangeZoom(MapZoomLevel.Medium);
        Program.True(layer.Enabled && !binding.FinishPreparation(default, 2, 1) && layer.Opacity == 0,
            "等待异步资源期间不消耗渐入时间");
        binding.ChangeZoom(MapZoomLevel.Near);
        Program.True(!layer.Enabled, "未就绪就切走应立即停用");
        binding.ChangeZoom(MapZoomLevel.Medium);
        layer.Ready = true;
        binding.FinishPreparation(default, 0.5, 1);
        Program.True(layer.Opacity == 0.5f && layer.Enabled, "就绪后渐入");
        binding.Bind(mode.Capture(null), MapZoomLevel.Medium);
        Program.True(layer.Opacity == 0.5f, "同模式数据更新保持正在进行的过渡");
        int contexts = layer.Contexts;
        binding.ChangeZoom(MapZoomLevel.Far);
        binding.FinishPreparation(default, 0.5, 1);
        Program.True(layer.Opacity == 0.25f && layer.Enabled, "淡出期间应保持图层可用");
        binding.ChangeZoom(MapZoomLevel.Medium);
        binding.FinishPreparation(default, 0.5, 1);
        Program.True(layer.Opacity == 0.625f && layer.Contexts == contexts, "反向缩放复用资源，保持连续");
        binding.FinishPreparation(default, 1, 1);
        binding.ChangeZoom(MapZoomLevel.Near);
        binding.FinishPreparation(default, 1, 1);
        Program.True(!layer.Enabled && layer.Opacity == 0 && layer.Contexts == contexts + 1, "淡出完成后只停用一次");
    }
}
