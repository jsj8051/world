using System;
using Godot;
using World.Utils;

namespace World.Render;

/// <summary>借用查看器的格心网格，世界事实变化时只更新地形纹理。</summary>
internal sealed partial class TerrainSurface : MeshInstance3D
{
	readonly ShaderMaterial _material;
	ImageTexture _texture;

	internal TerrainSurface(ArrayMesh mesh)
	{
		Name = "NaturalTerrain";
		CastShadow = ShadowCastingSetting.Off;
		if (!ShaderMaterialFactory.TryCreate("res://shaders/natural_terrain.gdshader", "[TERRAIN]", out _material))
		{
			throw new InvalidOperationException("无法加载地形材质。");
		}
		MaterialOverride = _material;
		Mesh = mesh;
	}

	internal void SetDetail(TerrainSurfaceRule rule, MapZoomBlend zoom)
	{
		_material.SetShaderParameter("coast_detail", rule.Coast.Sample(zoom));
		_material.SetShaderParameter("relief_detail", rule.Relief.Sample(zoom));
		_material.SetShaderParameter("vegetation_detail", rule.Vegetation.Sample(zoom));
		_material.SetShaderParameter("regional_detail", rule.RegionalTexture.Sample(zoom));
		_material.SetShaderParameter("local_detail", rule.LocalTexture.Sample(zoom));
	}

	internal void Upload(MapTextureData fields)
	{
		using var image = Image.CreateFromData(fields.Width, fields.Height, false, Image.Format.Rgbah, fields.Pixels);
		if (_texture != null) _texture.Update(image);
		else
		{
			_texture = ImageTexture.CreateFromImage(image);
			using Variant terrain = _texture;
			_material.SetShaderParameter("terrain_fields", terrain);
		}
	}

	internal void ReleaseResources()
	{
		Mesh = null;
		MaterialOverride = null;
		_material.Dispose();
		_texture?.Dispose();
	}
}
