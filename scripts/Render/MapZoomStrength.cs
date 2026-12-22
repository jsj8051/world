using System;

namespace World.Render;

/// <summary>远、中、近三档的归一化显示强度。零表示隐藏，1 表示完整显示。</summary>
public readonly record struct MapZoomStrength
{
    public static MapZoomStrength Full => new(1, 1, 1);
    public float Far { get; }
    public float Medium { get; }
    public float Near { get; }

    public MapZoomStrength(float far, float medium, float near)
    {
        Far = Validate(far, nameof(far));
        Medium = Validate(medium, nameof(medium));
        Near = Validate(near, nameof(near));
    }

    static float Validate(float value, string name) => value is >= 0 and <= 1
        ? value : throw new ArgumentOutOfRangeException(name, "图层强度必须在 0 到 1 之间。");

    public float At(MapZoomLevel level) => level switch
    {
        MapZoomLevel.Far => Far,
        MapZoomLevel.Medium => Medium,
        MapZoomLevel.Near => Near,
        _ => throw new ArgumentOutOfRangeException(nameof(level))
    };

    public float Sample(MapZoomBlend blend) => Far == Medium && Medium == Near
        ? Far : Math.Clamp(blend.Sample(Far, Medium, Near), 0f, 1f);
}
