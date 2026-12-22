using Godot;
using World.Utils;

namespace World.Render;

/// <summary>保留与新网格对应的格心纹理，直到最后一个表面上传完成。</summary>
internal sealed class TerrainMeshUpload(MapSurfaceData data)
	: MeshBatchUpload<TerrainMeshData>(data.TerrainParts, Upload)
{
	internal MapTextureData Fields { get; } = data.Texture;

	static void Upload(ArrayMesh mesh, TerrainMeshData part)
		=> MeshSurfaceUpload.Add(mesh, Mesh.PrimitiveType.Triangles, part.Positions, part.Indices, part.Texels);
}
