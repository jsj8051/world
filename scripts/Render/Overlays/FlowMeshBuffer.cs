using System;
using System.Runtime.InteropServices;
using Godot;
using World.Utils;

namespace World.Render;

/// <summary>一个工作区持有一页 RGBA32F。每个中心点写入两个连续纹素，左右顶点共用。</summary>
internal sealed class FlowMeshBuffer(int width, int height)
{
	internal const int TexelsPerPoint = 2;
	const float EndTaperWidth = 0.07f;
	internal readonly byte[] Pixels = new byte[width * height * 4 * sizeof(float)];
	int _cursor;

	internal bool Fits(int width, int height) => Pixels.Length == width * height * 4 * sizeof(float);

	internal void Clear()
	{
		_cursor = 0;
		Array.Clear(Pixels);
	}

	internal void AddLine(FlowLine line, float radius, Func<FlowPoint, FlowStyle> styleAt)
	{
		var values = MemoryMarshal.Cast<byte, float>(Pixels);
		var points = line.Points;
		int n = points.Length;
		float travel = 0f;
		for (int i = 0; i < n; i++)
		{
			var point = points[i];
			var p = point.Position;
			var previous = points[i == 0 ? 0 : i - 1];
			var next = points[i + 1 == n ? i : i + 1];
			if (i > 0) travel += (p - previous.Position).Length() / Mathf.Max(previous.Speed, 0.05f);
			var side = SphericalRibbon.SideAt(previous.Position, p, next.Position, out bool degenerate);
			if (degenerate)
			{
				var axis = Mathf.Abs(p.Y) < 0.9f ? Vector3.Up : Vector3.Right;
				side = p.Cross(axis).Normalized();
			}

			var style = styleAt(point);
			float fade = MathOps.EndTaper(i / (n - 1f), EndTaperWidth);
			var center = p * radius;
			values[_cursor++] = center.X;
			values[_cursor++] = center.Y;
			values[_cursor++] = center.Z;
			values[_cursor++] = travel;
			// 保留 Godot 法线的双 16 位八面体编码和 RGBA8 颜色。24 位无符号整数可由 float 精确表示。
			var oct = side.OctahedronEncode();
			values[_cursor++] = (int)(oct.X * 65535f) * 256 + Channel(style.Color.R);
			values[_cursor++] = (int)(oct.Y * 65535f) * 256 + Channel(style.Color.G);
			// 第三个分量的高字节存稀疏度。默认全密度写零，保留原有色值和端点渐隐。
			values[_cursor++] = (Channel(1f - style.Density) << 16) | (Channel(style.Color.B) << 8) | Channel(fade);
			values[_cursor++] = style.Width;
		}
	}

	static int Channel(float value) => (int)(Mathf.Clamp(value, 0f, 1f) * 255f);
}
