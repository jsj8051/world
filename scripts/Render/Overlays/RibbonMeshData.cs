using Godot;

namespace World.Render;

/// <summary>已准备好的带状或点状几何。只有场景线程调用上传方法。</summary>
internal sealed record RibbonMeshData(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs,
	Vector2[] Parameters, Color[] Colors, int[] Indices)
{
	internal void UploadTo(ArrayMesh mesh)
	{
		if (Positions.Length == 0) return;
		using var arrays = new Godot.Collections.Array();
		arrays.Resize((int)Mesh.ArrayType.Max);
		arrays[(int)Mesh.ArrayType.Vertex] = Positions;
		arrays[(int)Mesh.ArrayType.Normal] = Normals;
		arrays[(int)Mesh.ArrayType.TexUV] = Uvs;
		arrays[(int)Mesh.ArrayType.TexUV2] = Parameters;
		arrays[(int)Mesh.ArrayType.Color] = Colors;
		if (Indices != null) arrays[(int)Mesh.ArrayType.Index] = Indices;
		mesh.AddSurfaceFromArrays(Indices == null ? Mesh.PrimitiveType.Points : Mesh.PrimitiveType.Triangles, arrays);
	}
}
