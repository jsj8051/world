using System;
using Godot;
using World.H3Grid;
using World.Utils;

namespace World.Render;

/// <summary>每个相邻格心三元组构成一个三角面。所有面共享格心顶点，跨基格和极点连续。</summary>
internal sealed partial class TerrainSurface : MeshInstance3D
{
	readonly ShaderMaterial _material;
	ImageTexture _texture;

	internal TerrainSurface(Ball ball, int[] indices)
	{
		Name = "NaturalTerrain";
		CastShadow = ShadowCastingSetting.Off;
		if (!ShaderMaterialFactory.TryCreate("res://shaders/natural_terrain.gdshader", "[TERRAIN]", out _material))
			throw new InvalidOperationException("无法加载地形材质。");
		MaterialOverride = _material;
		Mesh = BuildSphere(ball, indices);
	}

	internal void Upload(MapTextureData fields)
	{
		using var image = Image.CreateFromData(fields.Width, fields.Height, false, Image.Format.Rgbah, fields.Pixels);
		if (_texture != null) _texture.Update(image);
		else
		{
			_texture = ImageTexture.CreateFromImage(image);
			_material.SetShaderParameter("terrain_fields", _texture);
		}
	}

	static ArrayMesh BuildSphere(Ball ball, int[] indices)
	{
		using var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Godot.Mesh.ArrayType.Max);
		arrays[(int)Godot.Mesh.ArrayType.Vertex] = ball.CellCenters;
		arrays[(int)Godot.Mesh.ArrayType.Index] = indices;
		var mesh = new ArrayMesh();
		mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
		return mesh;
	}
}
