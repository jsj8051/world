using System;
using Godot;

namespace World.Render;

/// <summary>固定数值域及其 sRGB 色带。可用掩码在同一数值的两种配色间选择。</summary>
public sealed class ScalarScale
{
    const int Samples = 1024;
    readonly Func<float, bool, Color> _colorAt;
    public float Minimum { get; }
    public float Maximum { get; }
    internal MapTextureData Palette { get; }

    public ScalarScale(float minimum, float maximum, Func<float, bool, Color> colorAt = null)
    {
        if (!float.IsFinite(minimum) || !float.IsFinite(maximum) || maximum <= minimum)
            throw new ArgumentException("连续表面的值域必须有限且递增。");
        Minimum = minimum;
        Maximum = maximum;
        _colorAt = colorAt;
        if (colorAt != null) Palette = BuildPalette();
    }

    public Color ColorAt(float value, bool masked = false)
    {
        value = Math.Clamp(value, Minimum, Maximum);
        if (_colorAt != null) return _colorAt(value, masked);
        float gray = (value - Minimum) / (Maximum - Minimum);
        return new Color(gray, gray, gray);
    }

    internal MapTextureData BuildPalette()
    {
        var pixels = new byte[Samples * 2 * 4];
        for (int row = 0; row < 2; row++)
        for (int i = 0; i < Samples; i++)
        {
            float value = float.Lerp(Minimum, Maximum, i / (Samples - 1f));
            var color = ColorAt(value, row == 1);
            int offset = (row * Samples + i) * 4;
            pixels[offset] = (byte)color.R8;
            pixels[offset + 1] = (byte)color.G8;
            pixels[offset + 2] = (byte)color.B8;
            pixels[offset + 3] = 255;
        }
        return new MapTextureData(Samples, 2, pixels);
    }
}
