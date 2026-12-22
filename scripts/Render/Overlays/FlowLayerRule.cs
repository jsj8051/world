using System;

namespace World.Render;

/// <summary>控制各档显示的流线比例，局部密度由采样点的样式决定。</summary>
public sealed record FlowLayerRule(MapOverlay Layer, Func<MapMode, MapZoomLevel, bool> VisibleWhen = null)
    : MapOverlayRule(Layer, VisibleWhen)
{
    public MapZoomStrength Density { get; init; } = MapZoomStrength.Full;
    /// <summary>各档的最短可见弧长，单位为弧度。零保留全部流线。</summary>
    public MapZoomStrength MinimumArcRadians { get; init; }
}
