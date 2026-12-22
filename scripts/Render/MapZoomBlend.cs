using System;

namespace World.Render;

/// <summary>三个视距的当前贡献。按档位取样可以让任意数值在缩放时连续变化。</summary>
public readonly record struct MapZoomBlend(float Far, float Medium, float Near)
{
    public static MapZoomBlend At(MapZoomLevel level) => level switch
    {
        MapZoomLevel.Far => new(1, 0, 0),
        MapZoomLevel.Medium => new(0, 1, 0),
        MapZoomLevel.Near => new(0, 0, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };

    public float Sample(float far, float medium, float near) => Far * far + Medium * medium + Near * near;

    internal static MapZoomBlend Interpolate(MapZoomBlend from, MapZoomBlend to, float t)
        => new(float.Lerp(from.Far, to.Far, t), float.Lerp(from.Medium, to.Medium, t), float.Lerp(from.Near, to.Near, t));
}
