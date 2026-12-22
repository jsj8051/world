using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using World.H3Grid;

namespace World.Render;

/// <summary>独立上传的地形三角面。接缝两边复制同一格心坐标与纹素地址，局部编号仅用于索引。</summary>
internal sealed record TerrainMeshData(Vector3[] Positions, Vector2[] Texels, int[] Indices)
{
	internal const int VertexLimit = 32768;

	internal static TerrainMeshData[] Build(Ball ball, CancellationToken token)
	{
		var triangles = TerrainTopology.Triangulate(ball, token);
		var (columns, _) = MapTextureData.CellSize(ball.CellIds.Length);
		var parts = new List<TerrainMeshData>();
		var local = new int[ball.CellIds.Length];
		var cells = new int[Math.Min(VertexLimit, local.Length)];
		int cursor = 0;
		while (cursor < triangles.Length)
		{
			token.ThrowIfCancellationRequested();
			int start = cursor, count = 0;
			// 一次接收完整三角形，保留原来的绕序和面序。
			while (cursor < triangles.Length && count <= VertexLimit - 3)
			{
				for (int corner = 0; corner < 3; corner++)
				{
					int cell = triangles[cursor];
					if (local[cell] == 0)
					{
						cells[count++] = cell;
						local[cell] = count;
					}
					triangles[cursor++] = local[cell] - 1;
				}
			}
			var positions = new Vector3[count];
			var texels = new Vector2[count];
			for (int i = 0; i < count; i++)
			{
				int cell = cells[i];
				positions[i] = ball.CellCenters[cell];
				texels[i] = new Vector2(cell % columns, cell / columns);
				local[cell] = 0;
			}
			parts.Add(new TerrainMeshData(positions, texels, triangles[start..cursor]));
		}
		return parts.ToArray();
	}
}
