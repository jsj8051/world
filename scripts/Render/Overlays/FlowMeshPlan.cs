using System;
using System.Collections.Generic;
using System.Threading;
using Godot;

namespace World.Render;

internal readonly record struct FlowPoint(Vector3 Position, int Cell, float Speed);
internal readonly record struct FlowStyle(Color Color, float Width, float Density = 1f);
internal sealed class FlowLine(ReadOnlyMemory<FlowPoint> points)
{
	internal ReadOnlySpan<FlowPoint> Points => points.Span;
	internal float ArcRadians { get; init; }
	internal float Phase;
}

/// <summary>整条流线分配在同一个纹理页中。各实例共享带状模板，仅需记录首点、长度、动画相位和页号。</summary>
internal sealed class FlowMeshPlan
{
	const int PointsPerRow = 256;
	const int RowsPerPage = 128;
	internal const int InstanceFloats = 16; // 单位变换 3×4 和 INSTANCE_CUSTOM
	readonly List<FlowLine> _lines;
	readonly Func<FlowPoint, FlowStyle> _style;
	readonly List<(int Start, int End)> _pages = new();

	internal float Radius { get; }
	internal int Width => PointsPerRow * FlowMeshBuffer.TexelsPerPoint;
	internal int Height { get; }
	internal int Count => _pages.Count;
	internal int MaxPoints { get; }
	internal float[] Instances { get; }
	internal long PayloadBytes => (long)Count * Width * Height * 4 * sizeof(float) +
		Instances.LongLength * sizeof(float) + (long)MaxPoints * 2 * 3 * sizeof(float);

	internal FlowMeshPlan(List<FlowLine> lines, float radius, Func<FlowPoint, FlowStyle> style)
	{
		_lines = lines;
		Radius = radius;
		_style = style;
		Instances = new float[lines.Count * InstanceFloats];
		int first = 0, offset = 0;
		for (int i = 0; i < lines.Count; i++)
		{
			int points = lines[i].Points.Length;
			if (points is < 2 or > PointsPerRow * RowsPerPage)
				throw new ArgumentException("流线长度超出单个纹理页的范围。", nameof(lines));
			if (offset + points > PointsPerRow * RowsPerPage)
			{
				_pages.Add((first, i));
				first = i;
				offset = 0;
			}
			// MultiMesh.Transform3D 的行主序 3×4 单位变换，位置由顶点着色器读取。
			var row = Instances.AsSpan(i * InstanceFloats, InstanceFloats);
			row[0] = row[5] = row[10] = 1f;
			row[12] = offset;
			row[13] = points;
			row[14] = lines[i].Phase;
			// 整数部分为纹理页。小数部分为弧长（当前双向积分约 0.5 弧度上限），不另占实例通道。
			row[15] = _pages.Count + Math.Clamp(lines[i].ArcRadians, 0f, 0.999f);
			offset += points;
			MaxPoints = Math.Max(MaxPoints, points);
			Height = Math.Max(Height, (offset + PointsPerRow - 1) / PointsPerRow);
		}
		if (first < lines.Count) _pages.Add((first, lines.Count));
	}

	internal FlowMeshBuffer PrepareBatch(int index, FlowMeshBuffer reusable, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		var buffer = reusable?.Fits(Width, Height) == true ? reusable : new FlowMeshBuffer(Width, Height);
		buffer.Clear();
		var (start, end) = _pages[index];
		for (int i = start; i < end; i++)
		{
			token.ThrowIfCancellationRequested();
			buffer.AddLine(_lines[i], Radius, _style);
		}
		return buffer;
	}
}
