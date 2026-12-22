using System;
using System.Collections.Generic;

namespace World.Render;

public enum MapSurfaceLayer
{
    Terrain, Elevation, Precipitation, Temperature, LandAndSea, Koppen
}

/// <summary>图层标识。绘制顺序由各模式的图层声明决定。</summary>
public enum MapOverlay
{
    CellBorders = 5,
    Contours = 6,
    OceanCurrent = 10,
    Wind = 20,
    Rivers = 30,
    Villages = 50
}

/// <summary>未指定时长时沿用查看器的设置，零表示立即切换。</summary>
public abstract record MapLayerRule
{
    double? _transitionSeconds;
    public double? TransitionSeconds
    {
        get => _transitionSeconds;
        init
        {
            if (value is double seconds && (!double.IsFinite(seconds) || seconds < 0))
                throw new ArgumentOutOfRangeException(nameof(TransitionSeconds));
            _transitionSeconds = value;
        }
    }
}

public record MapSurfaceRule(MapSurfaceLayer Layer) : MapLayerRule;

/// <summary>模式选项决定图层是否可用，视距配置决定可用时的强度。</summary>
public record MapOverlayRule(MapOverlay Layer, Func<MapMode, MapZoomLevel, bool> VisibleWhen = null) : MapLayerRule
{
    public int DrawOrder { get; init; }
    public MapZoomStrength Opacity { get; init; } = MapZoomStrength.Full;

    public float OpacityAt(MapMode mode, MapZoomLevel zoom)
        => VisibleWhen?.Invoke(mode, zoom) == false ? 0 : Opacity.At(zoom);
}

/// <summary>模式恰好包含一个表面图层，另有零个或多个不可重复的要素图层。</summary>
public sealed class MapModeLayers
{
    public MapSurfaceRule SurfaceRule { get; }
    public MapSurfaceLayer Surface => SurfaceRule.Layer;
    public IReadOnlyList<MapOverlayRule> Overlays { get; }

    public MapModeLayers(MapSurfaceLayer surface, params MapOverlayRule[] overlays)
        : this(new MapSurfaceRule(surface), overlays) { }

    public MapModeLayers(MapSurfaceRule surface, params MapOverlayRule[] overlays)
    {
        SurfaceRule = surface ?? throw new ArgumentNullException(nameof(surface));
        var registered = new HashSet<MapOverlay>();
        foreach (var rule in overlays)
        {
            ArgumentNullException.ThrowIfNull(rule);
            if (rule.Layer == MapOverlay.Contours && (rule is not ContourLayerRule || surface is not ScalarSurfaceRule))
                throw new ArgumentException("等值线需要连续标量表面和等值线配置。", nameof(overlays));
            if (rule.DrawOrder is < -128 or > 127)
                throw new ArgumentOutOfRangeException(nameof(overlays), "图层绘制顺序超出 Godot 材质优先级范围。");
            if (!registered.Add(rule.Layer))
                throw new ArgumentException($"地图模式重复声明图层 {rule.Layer}。", nameof(overlays));
        }
        var ordered = (MapOverlayRule[])overlays.Clone();
        Array.Sort(ordered, static (a, b) => a.DrawOrder.CompareTo(b.DrawOrder));
        Overlays = Array.AsReadOnly(ordered);
    }

    public MapOverlayRule RuleFor(MapOverlay layer)
    {
        foreach (var rule in Overlays)
            if (rule.Layer == layer) return rule;
        return null;
    }
}
