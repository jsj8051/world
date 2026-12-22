using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.Logic;
using World.Utils.H3;
using Godot;
using World.H3Grid;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class TerrainTopologyTests
{
	internal static void SurfaceIsClosed()
	{
		for (int resolution = 0; resolution <= 2; resolution++)
		{
			var ball = new Ball(resolution, 2f);
			var triangles = TerrainTopology.Triangulate(ball);
			var edges = new HashSet<(int, int)>();
			for (int i = 0; i < triangles.Length; i += 3)
			{
				int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
				Vector3 normal = (ball.CellDirs[b] - ball.CellDirs[a]).Cross(ball.CellDirs[c] - ball.CellDirs[a]);
				Program.True(normal.Dot(ball.CellDirs[a]) < 0, "地表三角形必须采用 Godot 正面绕序");
				Program.True(edges.Add((a, b)) && edges.Add((b, c)) && edges.Add((c, a)), "有重复的有向边");
			}
			foreach (var (a, b) in edges)
				Program.True(edges.Contains((b, a)), "球面接缝出现开口");
			Program.True(ball.CellIds.Length - edges.Count / 2 + triangles.Length / 3 == 2, "球面欧拉特征错误");
		}
	}

	internal static void TerrainBatchesPreserveCellAddresses()
	{
		var ids = new Ball(3, 2f).CellIds.ToArray();
		Array.Reverse(ids);
		var ball = new Ball(3, 2f, ids);
		var expected = TerrainTopology.Triangulate(ball);
		var parts = TerrainMeshData.Build(ball, default);
		Program.True(parts.Length > 1, "样本必须跨越多个地形批次");
		int width = MapTextureData.CellSize(ids.Length).Width;
		int cursor = 0;
		foreach (var part in parts)
		{
			Program.True(part.Positions.Length <= TerrainMeshData.VertexLimit && part.Indices.Length % 3 == 0,
				"地形批次超出顶点上限或截断了三角面");
			foreach (int local in part.Indices)
			{
				var texel = part.Texels[local];
				int cell = expected[cursor++];
				Program.True(texel.X == cell % width && texel.Y == cell / width && part.Positions[local] == ball.CellCenters[cell],
					"跨批次格心、纹素或三角形绕序发生变化");
			}
		}
		Program.True(cursor == expected.Length, "拆分后遗漏了地形三角面");
	}

	internal static void CellSurfaceMatchesSelection()
	{
		// 倒序格表模拟导入存档，专题图的纹素寻址不能依赖 H3 的默认遍历顺序。
		var original = new Ball(1, 2f);
		var ball = new Ball(1, 2f, original.CellIds.Reverse().ToArray());
		const int size = 32;
		foreach (ulong parent in H3.GetRes0Cells())
		{
			var mesh = CellMeshGeometry.Build(ball, parent, ball.Res, size, size);
			int vertex = 0, index = 0;
			foreach (ulong id in H3.CellToChildren(parent, ball.Res))
			{
				int cell = ball.CellIndexOf(id);
				var ring = CellQuery.RingOrdered(id, ball.CellDirs[cell]);
				var expectedUv = new Vector2((cell % size + 0.5f) / size, (cell / size + 0.5f) / size);
				Program.True(mesh.Uvs[vertex] == expectedUv && mesh.Positions[vertex].IsEqualApprox(ball.CellCenters[cell]),
					"格心没有映射到本格的纹素");
				for (int k = 0; k < ring.Length; k++)
				{
					int corner = vertex + k + 1;
					Program.True(mesh.Uvs[corner] == expectedUv &&
						mesh.Positions[corner].DistanceTo(ring[k] * ball.Radius) < 1e-5f, "专题图格界与选中环不一致");
					Program.True(mesh.Indices[index++] == vertex && mesh.Indices[index++] == corner &&
						mesh.Indices[index++] == vertex + 1 + (k + 1) % ring.Length, "格面扇区有缺失");
				}
				vertex += ring.Length + 1;
			}
			Program.True(vertex == mesh.Positions.Length && index == mesh.Indices.Length, "五边形存在冗余索引");
		}
	}

	internal static void WaterSurfacesFollowWorldFacts()
	{
		var facts = StaticWorldGenerator.Generate(new Ball(2, 2f), new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike }).Facts;
		var originalHeight = facts.HeightM.ToArray();
		var originalFlow = facts.Rivers.Downstream.ToArray();
		int mouths = 0;
		for (int i = 0; i < facts.Ball.CellIds.Length; i++)
		{
			var sample = TerrainSample.Read(facts, i);
			bool water = !facts.FinalLand[i] || facts.EnvironmentByCell[i].Terrain == Landform.Lake;
			Program.True((sample.Shore < 0) == water && sample.Lake == (water && facts.FinalLand[i]),
				"格心的水陆属性发生变化");
			float surface = sample.Lake
				? facts.Lakes.SurfaceElevationM[facts.Lakes.LakeOfBasin[facts.Lakes.DepressionIdOf[i]]]
				: facts.SeaLevelM;
			Program.True(sample.Height == facts.HeightM[i] - surface && float.IsFinite(sample.Shade), "相对水面的高差或坡向错误");
			if (facts.RiverTopology.NodeKind[i] != (int)RiverGraph.RiverNodeKind.Outlet) continue;
			var outlet = new[] { i };
			var path = new RiverDisplayPath(facts, new ReadOnlyRow<int>(outlet));
			int next = originalFlow[i];
			if (!water && next >= 0 && (!facts.FinalLand[next] || facts.EnvironmentByCell[next].Terrain == Landform.Lake))
			{
				mouths++;
				Program.True(path.Cells.Length == 2 && path.Cells[1] == next && path.Water[0] == 0f &&
					path.Water[^1] > 0.999f, "真实入水口的河道未接入水面");
			}
			else Program.True(path.Cells.Length == 1, "内流或干涸河道不应延长");
		}
		Program.True(mouths > 0, "样本需要覆盖真实河口");
		Program.True(originalHeight.SequenceEqual(facts.HeightM) && originalFlow.SequenceEqual(facts.Rivers.Downstream),
			"渲染不能修改原始高程和下游方向");
	}

	internal static void ChannelAnchorsStayFixed()
	{
		Vector3[] anchors = { Vector3.Up, new Vector3(0.01f, 1f, 0).Normalized(), new Vector3(0.02f, 1f, 0.008f).Normalized() };
		RiverPresentationSpline.Sample(anchors, null, null, out var path, out var segments);
		for (int i = 0; i < path.Length; i++)
		{
			int segment = segments[i];
			Vector3 a = anchors[segment], b = anchors[segment + 1];
			Vector3 chord = b - a;
			float t = Mathf.Clamp((path[i] - a).Dot(chord) / chord.LengthSquared(), 0, 1);
			Program.True(path[i].IsNormalized() && path[i].DistanceTo(a.Lerp(b, t).Normalized())
				<= RiverPresentationSpline.MaxDeviationRatio * chord.Length() + 1e-6f, "河弯偏离真实路径过远");
		}
		foreach (Vector3 anchor in anchors)
			Program.True(System.Array.Exists(path, point => point.IsEqualApprox(anchor)), "样条必须穿过原始河道锚点");
	}
}
