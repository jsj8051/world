using System;

namespace World.Render;

/// <summary>主线跨距以标量原单位表示，细线等分主线间隔。两组线共用零点。</summary>
public sealed record ContourLayerRule : MapOverlayRule
{
    public Func<MapMode, ContourIntervals> IntervalsFor { get; }
    public float MajorWidthPixels { get; }
    public float MinorWidthPixels { get; }
    public MapZoomStrength MinorStrength { get; init; }
    /// <summary>按等值线所在的数值区间选择 sRGB 灰度，顺序为低值区、高值区。</summary>
    public (float Low, float High) InkGray { get; init; } = (0.64f, 0.12f);

    public ContourLayerRule(float majorInterval, int subdivisions, float majorWidthPixels, float minorWidthPixels)
        : this(FixedIntervals(new ContourIntervals(majorInterval, subdivisions)), majorWidthPixels, minorWidthPixels) { }

    static Func<MapMode, ContourIntervals> FixedIntervals(ContourIntervals intervals) => _ => intervals;

    public ContourLayerRule(Func<MapMode, ContourIntervals> intervalsFor, float majorWidthPixels, float minorWidthPixels)
        : base(MapOverlay.Contours)
    {
        IntervalsFor = intervalsFor ?? throw new ArgumentNullException(nameof(intervalsFor));
        MajorWidthPixels = Positive(majorWidthPixels, nameof(majorWidthPixels));
        MinorWidthPixels = Positive(minorWidthPixels, nameof(minorWidthPixels));
    }

    static float Positive(float value, string name) => float.IsFinite(value) && value > 0
        ? value : throw new ArgumentOutOfRangeException(name);
}

public sealed record ContourIntervals
{
    public float Major { get; }
    public float Minor { get; }

    public ContourIntervals(float major, int subdivisions)
    {
        if (subdivisions < 2) throw new ArgumentOutOfRangeException(nameof(subdivisions));
        if (!float.IsFinite(major) || major / subdivisions <= 0) throw new ArgumentOutOfRangeException(nameof(major));
        Major = major;
        Minor = major / subdivisions;
    }
}
