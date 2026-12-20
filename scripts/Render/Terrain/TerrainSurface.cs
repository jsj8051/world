using System;
using Godot;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>每个相邻格心三元组构成一个三角面。所有面共享格心顶点，跨基格和极点连续。</summary>
internal sealed partial class TerrainSurface : MeshInstance3D
{
	readonly Ball _ball;
	readonly TerrainFieldTexture _fields;
	readonly ShaderMaterial _material;
	WeakReference<WorldFacts> _baked;

	internal TerrainSurface(Ball ball)
	{
		_ball = ball;
		_fields = new TerrainFieldTexture(ball.CellIds.Length);
		Name = "NaturalTerrain";
		CastShadow = ShadowCastingSetting.Off;
		if (!ShaderMaterialFactory.TryCreate("res://shaders/natural_terrain.gdshader", "[TERRAIN]", out _material))
			throw new InvalidOperationException("无法加载地形材质。");
		MaterialOverride = _material;
		Mesh = BuildSphere(ball);
	}

	internal void Bake(WorldFacts facts)
	{
		if (_baked != null && _baked.TryGetTarget(out var last) && ReferenceEquals(last, facts)) return;
		if (!ReferenceEquals(facts.Ball, _ball)) throw new ArgumentException("世界网格与地表不一致。", nameof(facts));
		var texture = _fields.Update(facts);
		if (_baked == null) _material.SetShaderParameter("terrain_fields", texture);
		_baked = new(facts);
	}

	static ArrayMesh BuildSphere(Ball ball)
	{
		using var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Godot.Mesh.ArrayType.Max);
		arrays[(int)Godot.Mesh.ArrayType.Vertex] = ball.CellCenters;
		arrays[(int)Godot.Mesh.ArrayType.Index] = TerrainTopology.Triangulate(ball);
		var mesh = new ArrayMesh();
		mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
		return mesh;
	}
}
