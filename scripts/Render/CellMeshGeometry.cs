using System;
using System.Threading;
using Godot;
using World.H3Grid;
using World.Utils;
using World.Utils.H3;

namespace World.Render;

/// <summary>为一个 H3 基格计算专题图的顶点、纹素地址和扇面索引。只使用只读球壳数据。</summary>
internal sealed record CellMeshGeometry(Vector3[] Positions, Vector2[] Uvs, int[] Indices)
{
	internal static CellMeshGeometry Build(Ball ball, ulong parent, int resolution, int width, int height,
		CancellationToken token = default)
	{
		ulong[] cells = H3.CellToChildren(parent, resolution);
		bool fullResolution = resolution == ball.Res;
		var positions = new Vector3[cells.Length * 7];
		var uvs = new Vector2[positions.Length];
		var indices = new int[cells.Length * 18];
		int vertex = 0;
		int index = 0;
		for (int i = 0; i < cells.Length; i++)
		{
			if ((i & 255) == 0) token.ThrowIfCancellationRequested();
			ulong cell = cells[i];
			int texel;
			Vector3 direction;
			if (fullResolution)
			{
				texel = ball.CellIndexOf(cell);
				direction = ball.CellDirs[texel];
			}
			else
			{
				var center = H3.CellToLatLng(cell);
				texel = ball.CellIndexOf(H3.LatLngToCell(center, ball.Res));
				direction = CoordUtil.LatLngToSphere(center, 1f);
			}
			var uv = new Vector2(((texel % width) + 0.5f) / width, ((texel / width) + 0.5f) / height);
			var ring = CellQuery.RingOrdered(cell, direction, fullResolution ? ball.Vertices : null);
			int centerIndex = vertex;
			positions[vertex] = direction * ball.Radius;
			uvs[vertex++] = uv;
			for (int k = 0; k < ring.Length; k++)
			{
				positions[vertex] = ring[k] * ball.Radius;
				uvs[vertex++] = uv;
				indices[index++] = centerIndex;
				indices[index++] = centerIndex + 1 + k;
				indices[index++] = centerIndex + 1 + (k + 1) % ring.Length;
			}
		}
		// 含五边形的块实际使用的顶点比预分配少一个。
		Array.Resize(ref positions, vertex);
		Array.Resize(ref uvs, vertex);
		Array.Resize(ref indices, index);
		return new CellMeshGeometry(positions, uvs, indices);
	}
}
