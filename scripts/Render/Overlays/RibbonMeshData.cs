using Godot;

namespace World.Render;

/// <summary>一批带状或点状几何。按提交给引擎的数组计算字节数，驱动实际分配取决于平台。</summary>
internal sealed record RibbonMeshData(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs,
	Vector2[] Parameters, Color[] Colors, int[] Indices)
{
	internal long PayloadBytes => MeasureBytes(Positions.Length, Indices?.Length ?? 0);

	internal static long MeasureBytes(int vertices, int indices)
		=> (long)vertices * (3 + 3 + 2 + 2 + 4) * sizeof(float) + (long)indices * sizeof(int);
}
