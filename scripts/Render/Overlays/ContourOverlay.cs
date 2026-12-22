using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>沿连续标量的等值位置绘制主线和细线，缩放时只改变细线强度。</summary>
internal sealed partial class ContourOverlay : MapMeshOverlay, IMapZoomBlendLayer, IScalarFieldLayer
{
    ScalarSurface _field;
    ShaderMaterial _material;
    ContourLayerRule _rule;
    MapZoomBlend _zoom = MapZoomBlend.At(MapZoomLevel.Medium);

    public MapOverlay Overlay => MapOverlay.Contours;

    public void BindField(ScalarSurface surface)
    {
        _field = surface;
        if (surface != null) return;
        Visible = false;
        Mesh = null;
        _material?.SetShaderParameter("field_values", default(Variant));
    }

    public void SetContext(WorldFacts facts, MapMode mode, bool enabled)
    {
        Visible = false;
        _rule = mode.Layers.RuleFor(Overlay) as ContourLayerRule;
        if (!enabled || _field == null || _rule == null) return;
        if (_material == null)
        {
            if (!ShaderMaterialFactory.TryCreate("res://shaders/contours.gdshader", "[CONTOURS]", out _material)) return;
            ApplyLayerMaterial(_material);
            CastShadow = ShadowCastingSetting.Off;
        }
        Mesh = _field.Mesh;
        using Variant values = _field.Values;
        _material.SetShaderParameter("field_values", values);
        var intervals = _rule.IntervalsFor(mode);
        _material.SetShaderParameter("field_range", new Vector2(_field.ColorScale.Minimum, _field.ColorScale.Maximum));
        _material.SetShaderParameter("intervals", new Vector2(intervals.Major, intervals.Minor));
        _material.SetShaderParameter("ink_gray", new Vector2(_rule.InkGray.Low, _rule.InkGray.High));
        _material.SetShaderParameter("widths_px", new Vector2(_rule.MajorWidthPixels, _rule.MinorWidthPixels));
        SetZoomBlend(_zoom);
        Visible = true;
    }

    public void SetZoomBlend(MapZoomBlend blend)
    {
        _zoom = blend;
        if (_rule != null) _material?.SetShaderParameter("minor_strength", _rule.MinorStrength.Sample(blend));
    }

    public void UpdateCamera(Camera3D camera) { }

    public override void _ExitTree()
    {
        Mesh = null;
        MaterialOverride = null;
        _material?.Dispose();
        _material = null;
        _field = null;
    }
}
