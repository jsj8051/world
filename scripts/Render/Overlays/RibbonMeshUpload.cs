using Godot;
using World.Utils;

namespace World.Render;

/// <summary>叠加图层的点和带状三角面共用相同的顶点通道。</summary>
internal sealed class RibbonMeshUpload(RibbonMeshData[] surfaces)
	: MeshBatchUpload<RibbonMeshData>(surfaces, Upload)
{
	static void Upload(ArrayMesh mesh, RibbonMeshData data)
	{
		var primitive = data.Indices == null ? Mesh.PrimitiveType.Points : Mesh.PrimitiveType.Triangles;
		MeshSurfaceUpload.Add(mesh, primitive, data.Positions, data.Indices, data.Uvs, data.Normals, data.Parameters, data.Colors);
	}
}
