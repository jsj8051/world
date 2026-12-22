using World.Utils;

namespace World.Render;

/// <summary>每个查看器独立推进图层的权重。资源就绪后才淡入，淡出结束后才停用。</summary>
internal sealed class MapLayerBinding(IMapLayer layer)
{
    readonly SmoothTransition<MapZoomBlend> _blend = new(MapZoomBlend.At(MapZoomLevel.Medium), MapZoomBlend.Interpolate);
    MapZoomStrength _opacity;
    MapOverlayRule _rule;
    MapMode _mode;
    bool _enabled;

    internal IMapLayer Layer { get; } = layer;

    internal void Bind(MapMode mode, MapZoomLevel zoom)
    {
        bool initial = _mode == null;
        var rule = mode.Layers.RuleFor(Layer.Overlay);
        var opacity = rule == null ? default : new MapZoomStrength(
            rule.OpacityAt(mode, MapZoomLevel.Far),
            rule.OpacityAt(mode, MapZoomLevel.Medium),
            rule.OpacityAt(mode, MapZoomLevel.Near));

        // 同一模式更新数据时保留动画进度。切换组合或切换显隐选项时立即应用新配置。
        if (initial || _mode.Layers != mode.Layers || _opacity != opacity)
            _blend.Reset(MapZoomBlend.At(zoom));
        _mode = mode;
        _rule = rule;
        _opacity = opacity;
        if (Layer is IMapLayerOrder ordered && rule != null) ordered.SetDrawOrder(rule.DrawOrder);

        bool active = opacity.At(zoom) > 0 || (Layer is IMapLayerOpacity && opacity.Sample(_blend.Value) > 0);
        SetEnabled(active);
        if (initial && Layer is IMapZoomLayer discrete) discrete.SetZoomLevel(zoom);
        ApplyBlend();
    }

    internal void ChangeZoom(MapZoomLevel zoom)
    {
        _blend.Retarget(MapZoomBlend.At(zoom));
        bool show = _opacity.At(zoom) > 0;
        // 未开始淡入时直接取消准备。已画出的图层在淡出期间继续持有资源。
        if (show != _enabled && (show || Layer is not IMapLayerOpacity || _opacity.Sample(_blend.Value) == 0))
            SetEnabled(show);
        if (Layer is IMapZoomLayer discrete) discrete.SetZoomLevel(zoom);
    }

    void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        Layer.SetContext(_mode.Facts, _mode, enabled);
    }

    void ApplyBlend()
    {
        if (Layer is IMapZoomBlendLayer continuous) continuous.SetZoomBlend(_blend.Value);
        if (Layer is IMapLayerOpacity fade) fade.SetOpacity(_opacity.Sample(_blend.Value));
    }

    internal bool FinishPreparation(TimeBudget budget, double delta, double defaultDuration)
    {
        if (Layer is IPreparedMapLayer prepared && !prepared.FinishPreparation(budget)) return false;
        if (!_blend.Advance(delta, _rule?.TransitionSeconds ?? defaultDuration)) return true;
        ApplyBlend();
        if (_enabled && Layer is IMapLayerOpacity && _opacity.Sample(_blend.Value) == 0)
            SetEnabled(false);
        return true;
    }
}
