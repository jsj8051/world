using System;
using System.Threading;
using Godot;
using World.H3Grid;
using World.Utils;
using World.Utils.H3;

namespace World.Render;

/// <summary>每档网格的方向范围和所有三角面到球心距离的保守下界。</summary>
internal readonly record struct CellMeshBounds(Vector3 Axis, float AngularRadius, float InnerRadiusRatio);

/// <summary>为一个 H3 基格计算专题图的顶点、纹素地址和扇面索引。只使用只读球壳数据。</summary>
internal sealed record CellMeshGeometry(Vector3[] Positions, Vector2[] Uvs, int[] Indices, CellMeshBounds Bounds)
{
	internal static CellMeshGeometry Build(Ball ball, ulong parent, int resolution, int width, int height,
		CancellationToken token = default, CellMeshGeometry reusable = null)
	{
		ulong[] cells = H3.CellToChildren(parent, resolution);
		Vector3 axis = CellQuery.CellDir(parent);
		float minimumAxisDot = 1f;
		float minimumCellDot = 1f;
		bool fullResolution = resolution == ball.Res;
		// 五边形基格在任意细分层都恰有一个五边形后代，少一个角和一个三角面。
		int missingCorner = H3.IsPentagon(parent) ? 1 : 0;
		int vertexCount = cells.Length * 7 - missingCorner;
		int indexCount = cells.Length * 18 - 3 * missingCorner;
		if (reusable != null && (reusable.Positions.Length != vertexCount || reusable.Uvs.Length != vertexCount ||
			reusable.Indices.Length != indexCount))
			throw new ArgumentException("复用的分块缓冲区与当前格面拓扑不匹配。", nameof(reusable));
		var positions = reusable?.Positions ?? new Vector3[vertexCount];
		var uvs = reusable?.Uvs ?? new Vector2[vertexCount];
		var indices = reusable?.Indices ?? new int[indexCount];
		var vertexIds = new ulong[6];
		Span<Vector3> corners = stackalloc Vector3[6];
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
			var ids = H3.ReadCellVertices(cell, vertexIds);
			var ring = corners[..ids.Length];
			CellQuery.OrderRing(ids, direction, fullResolution ? ball.Vertices : null, ring);
			int centerIndex = vertex;
			minimumAxisDot = MathF.Min(minimumAxisDot, axis.Dot(direction));
			positions[vertex] = direction * ball.Radius;
			uvs[vertex++] = uv;
			for (int k = 0; k < ring.Length; k++)
			{
				minimumAxisDot = MathF.Min(minimumAxisDot, axis.Dot(ring[k]));
				// 三角形上任意点沿本格方向的投影不小于三顶点中最小的投影。
				minimumCellDot = MathF.Min(minimumCellDot, direction.Dot(ring[k]));
				positions[vertex] = ring[k] * ball.Radius;
				uvs[vertex++] = uv;
				indices[index++] = centerIndex;
				indices[index++] = centerIndex + 1 + k;
				indices[index++] = centerIndex + 1 + (k + 1) % ring.Length;
			}
		}
		if (vertex != positions.Length || index != indices.Length)
			throw new InvalidOperationException("专题图分块的角点或三角面数量与球壳拓扑不一致。");
		const float tolerance = 1e-6f;
		var bounds = new CellMeshBounds(axis, MathF.Acos(MathF.Max(-1f, minimumAxisDot - tolerance)),
			minimumCellDot - tolerance);
		return new CellMeshGeometry(positions, uvs, indices, bounds);
	}
}
