using System;
using Godot;
using World.Utils;

namespace World.Render;

/// <summary>持有当前标量纹理，借用查看器的格心网格。等值线读取同一份未量化的标量。</summary>
internal sealed partial class ScalarSurface : MeshInstance3D
{
    readonly ShaderMaterial _material;
    internal ImageTexture Values { get; private set; }
    ImageTexture _palette;
    internal ScalarScale ColorScale { get; private set; }

    internal ScalarSurface(ArrayMesh mesh)
    {
        if (!ShaderMaterialFactory.TryCreate("res://shaders/scalar_surface.gdshader", "[FIELD]", out _material))
            throw new InvalidOperationException("无法加载连续标量材质。");
        Name = "ScalarSurface";
        CastShadow = ShadowCastingSetting.Off;
        Mesh = mesh;
        MaterialOverride = _material;
    }

    internal void Upload(ScalarScale scale, bool hasMask, MapTextureData data)
    {
        var format = hasMask ? Image.Format.Rgf : Image.Format.Rf;
        using var image = Image.CreateFromData(data.Width, data.Height, false, format, data.Pixels);
        if (Values == null)
        {
            Values = ImageTexture.CreateFromImage(image);
            using Variant texture = Values;
            _material.SetShaderParameter("field_values", texture);
        }
        else if (Values.GetFormat() != format) Values.SetImage(image);
        else Values.Update(image);
        if (ReferenceEquals(ColorScale, scale)) return;
        ColorScale = scale;
        _material.SetShaderParameter("field_range", new Vector2(scale.Minimum, scale.Maximum));
        _material.SetShaderParameter("use_palette", scale.Palette != null);
        if (scale.Palette is not { } palette) return;
        using var ramp = Image.CreateFromData(palette.Width, palette.Height, false, Image.Format.Rgba8, palette.Pixels);
        if (_palette == null)
        {
            _palette = ImageTexture.CreateFromImage(ramp);
            using Variant binding = _palette;
            _material.SetShaderParameter("field_palette", binding);
        }
        else _palette.Update(ramp);
    }

    internal void ReleaseResources()
    {
        Mesh = null;
        MaterialOverride = null;
        _material.Dispose();
        _palette?.Dispose();
        Values?.Dispose();
    }
}
