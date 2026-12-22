using System;
using Godot;

namespace World.Utils;

/// <summary>上传一个表面，提交后立即释放中间数组和各通道的临时 Variant 引用。</summary>
internal static class MeshSurfaceUpload
{
	internal static void Add(ArrayMesh mesh, Mesh.PrimitiveType primitive, Span<Vector3> positions,
		Span<int> indices = default, Span<Vector2> uvs = default, Span<Vector3> normals = default,
		Span<Vector2> uv2 = default, Span<Color> colors = default)
	{
		using var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		void Set(Mesh.ArrayType channel, Variant value)
		{
			using (value) arrays[(int)channel] = value;
		}

		Set(Mesh.ArrayType.Vertex, positions);
		if (!indices.IsEmpty) Set(Mesh.ArrayType.Index, indices);
		if (!uvs.IsEmpty) Set(Mesh.ArrayType.TexUV, uvs);
		if (!normals.IsEmpty) Set(Mesh.ArrayType.Normal, normals);
		if (!uv2.IsEmpty) Set(Mesh.ArrayType.TexUV2, uv2);
		if (!colors.IsEmpty) Set(Mesh.ArrayType.Color, colors);
		int before = mesh.GetSurfaceCount();
		mesh.AddSurfaceFromArrays(primitive, arrays);
		if (mesh.GetSurfaceCount() != before + 1)
			throw new InvalidOperationException($"Godot 未能上传网格表面，顶点数 {positions.Length}。");
	}
}
