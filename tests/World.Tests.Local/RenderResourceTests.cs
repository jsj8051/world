using System;
using System.Linq;
using System.Runtime.InteropServices;
using Godot;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class RenderResourceTests
{
	static RibbonSample Sample(int i) => new(new Vector3(i, 0, 0), Vector3.Up, i,
		new Vector2(0.5f, i), new Color(0.1f, 0.2f, 0.3f, 0.4f));

	internal static void RibbonBatches()
	{
		const int length = RibbonMeshBuilder.VertexLimit + 3;
		var builder = new RibbonMeshBuilder();
		builder.AddStrip(1, Sample);
		builder.AddStrip(length, Sample);
		builder.AddStrip(2, i => Sample(i + length + 10));
		var parts = builder.Finish();
		Program.True(parts.Length == 3, "长线应分为三批，末批应与下条短线共用");
		int segments = 0;
		foreach (var part in parts)
		{
			int vertices = part.Positions.Length;
			Program.True(vertices <= RibbonMeshBuilder.VertexLimit && vertices % 2 == 0 &&
				part.PayloadBytes == 56L * vertices + 4L * part.Indices.Length, "顶点数或字节数异常");
			for (int i = 0; i < part.Indices.Length; i += 6)
			{
				int a = part.Indices[i];
				int expected = segments == length - 1 ? length + 10 : segments;
				Program.True(a % 2 == 0 && part.Indices[i + 1] == a + 1 && part.Indices[i + 2] == a + 2 &&
					part.Indices[i + 3] == a + 1 && part.Indices[i + 4] == a + 3 && part.Indices[i + 5] == a + 2,
					"局部索引或四边形绕序异常");
				for (int offset = 0; offset < 4; offset++)
				{
					int j = a + offset;
					var sample = Sample(expected + offset / 2);
					Program.True(part.Positions[j] == sample.Position && part.Normals[j] == sample.Side &&
						part.Parameters[j] == sample.Parameters && part.Colors[j] == sample.Color &&
						part.Uvs[j] == new Vector2(sample.U, offset % 2 == 0 ? -1 : 1), "接缝或线条的顶点属性错位");
				}
				segments++;
			}
		}
		Program.True(segments == length, "线段缺失、重复或跨路径相连");
	}

	internal static void FlowBufferReuse()
	{
		var path = Enumerable.Range(0, 512)
			.Select(i => new FlowPoint(new Vector3(1, i * 0.001f, 0).Normalized(), i, 0.5f)).ToArray();
		var lines = Enumerable.Range(0, 64).Select(i => new FlowLine(path) { Phase = i / 64f }).ToList();
		lines.Add(new FlowLine(path[..3]) { Phase = 0.875f, ArcRadians = 0.25f });
		var plan = new FlowMeshPlan(lines, 2f, point => new FlowStyle(new Color(1, 0.5f, 0.25f), point.Cell + 1));
		var buffer = plan.PrepareBatch(0, null, default);
		var values = MemoryMarshal.Cast<byte, float>(buffer.Pixels);
		Program.True(plan.Count == 2 && plan.MaxPoints == path.Length && plan.Instances.Length == lines.Count * 16 &&
			values[512 * 8 + 3] == 0f && plan.Instances[16 + 14] == 1f / 64f, "每条线应独立计时并保留相位");
		for (int i = 0; i < lines.Count; i++)
		{
			var row = plan.Instances.AsSpan(16 * i, 16);
			Program.True(row[0] == 1 && row[5] == 1 && row[10] == 1 && row[12] == i % 64 * 512 &&
				row[13] == lines[i].Points.Length && row[14] == lines[i].Phase && (int)row[15] == i / 64 &&
				row[15] - (int)row[15] == lines[i].ArcRadians, "流线的相位、弧长和纹理页必须独立编码");
		}
		var tail = plan.PrepareBatch(1, buffer, default);
		Program.True(ReferenceEquals(tail, buffer) && !tail.Pixels.AsSpan(3 * 32).ContainsAnyExcept((byte)0),
			"短页混入了上一页的数据");
		for (int i = 0; i < 3; i++)
		{
			var record = values.Slice(i * 8, 8);
			int x = (int)record[4], y = (int)record[5], z = (int)record[6];
			var side = Vector3.OctahedronDecode(new Vector2(x >> 8, y >> 8) / 65535f);
			Program.True(new Vector3(record[0], record[1], record[2]) == path[i].Position * 2f &&
				side.Dot(Vector3.Back) > 0.99999f && record[7] == i + 1 &&
				(x & 255) == 255 && (y & 255) == 127 && (z >> 8) == 63 && (z & 255) == (i == 1 ? 255 : 0),
				"中心点、横向、线宽、颜色或淡出错误");
		}
		Program.True(values[3] == 0 && values[11] == (path[1].Position - path[0].Position).Length() / 0.5f,
			"行进时间必须从当前流线首点重新累计");

		var varied = new FlowMeshPlan([lines[^1]], 2f,
			point => new FlowStyle(new Color(1, 0.5f, 0.25f), 2f, point.Cell / 2f));
		var packed = MemoryMarshal.Cast<byte, float>(varied.PrepareBatch(0, null, default).Pixels);
		Program.True((int)packed[6] >> 16 == 255 && (int)packed[14] >> 16 == 127 && (int)packed[22] >> 16 == 0 &&
			((int)packed[14] & 65535) == (63 << 8 | 255), "局部密度必须独立编码，不影响蓝色通道和端点淡出");
	}

	internal static void PointBatches()
	{
		var builder = new RibbonMeshBuilder();
		builder.AddStrip(2, Sample);
		for (int i = 0; i <= RibbonMeshBuilder.VertexLimit; i++) builder.AddPoint(Sample(i));
		builder.AddStrip(2, Sample);
		var parts = builder.Finish();
		Program.True(parts.Length == 4 && parts[0].Indices.Length == 6 && parts[3].Indices.Length == 6 &&
			parts[1].Indices == null && parts[2].Indices == null, "河口点和三角面混合");
		Program.True(parts[1].Positions.Length == RibbonMeshBuilder.VertexLimit && parts[2].PayloadBytes == 56 &&
			parts[2].Positions.Single() == Sample(RibbonMeshBuilder.VertexLimit).Position, "河口点丢失或大小错误");
	}

	sealed class Resource : IDisposable
	{
		internal int Disposals;
		public void Dispose() => Disposals++;
	}

	internal static void ResourceOwnership()
	{
		var a = new Resource();
		var b = new Resource();
		var c = new Resource();
		var d = new Resource();
		using (var cache = new ResourceCache<int, Resource>(2, 100))
		{
			cache.Store(1, a, 40);
			cache.Store(2, b, 40);
			Program.True(cache.TryTake(1, out var taken, out long bytes) && taken == a && bytes == 40, "取出缓存失败");
			cache.Store(1, taken, bytes);
			cache.MakeRoom(55);
			Program.True(a.Disposals == 0 && b.Disposals == 1 && !cache.TryTake(2, out _, out _), "未提前释放最久未用的项");
			cache.Store(3, c, 55);
			cache.MakeRoom(65);
			Program.True(a.Disposals == 1 && c.Disposals == 1, "没有为大网格腾出足够字节");
			c = new Resource();
			cache.Store(3, c, 55);
			cache.Store(4, d, 1);
			cache.Store(5, new Resource(), 1);
			Program.True(c.Disposals == 1 && d.Disposals == 0, "未遵守缓存数量限制");
			var oversize = new Resource();
			cache.Store(6, oversize, 101);
			Program.True(oversize.Disposals == 1 && cache.TryTake(4, out taken, out _) && taken == d, "超大资源滞留或误淘汰");
		}
		Program.True(c.Disposals == 1 && d.Disposals == 0 && a.Disposals == 1 && b.Disposals == 1, "资源所有权混乱");
		d.Dispose();
	}
}
