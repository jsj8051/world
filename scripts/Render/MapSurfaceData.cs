using System;
using System.Threading;
using World.Logic;

namespace World.Render;

/// <summary>一个请求独占的像素数据，完成后交给场景线程上传。</summary>
internal sealed record MapTextureData(int Width, int Height, byte[] Pixels)
{
	internal static (int Width, int Height) CellSize(int count)
	{
		int width = (int)Math.Ceiling(Math.Sqrt(count));
		return (width, (count + width - 1) / width);
	}

	internal static MapTextureData CellColors(MapMode mode, int count, CancellationToken token)
	{
		mode.BeginBake(token);
		var (width, height) = CellSize(count);
		var pixels = new byte[width * height * 4];
		for (int i = 0; i < count; i++)
		{
			if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
			var color = mode.CellColorAt(i).SrgbToLinear();
			int offset = i * 4;
			pixels[offset] = (byte)Math.Round(color.R * 255f);
			pixels[offset + 1] = (byte)Math.Round(color.G * 255f);
			pixels[offset + 2] = (byte)Math.Round(color.B * 255f);
			pixels[offset + 3] = 255;
		}
		return new MapTextureData(width, height, pixels);
	}
}

/// <summary>格心三角网只在首次显示地形时准备。专题图共用分块网格。</summary>
internal sealed record MapSurfaceData(MapTextureData Texture, int[] TerrainIndices)
{
	internal static MapSurfaceData Prepare(WorldFacts facts, MapMode mode, bool needTopology, CancellationToken token)
	{
		if (mode is not TerrainMode)
			return new MapSurfaceData(MapTextureData.CellColors(mode, facts.Ball.CellIds.Length, token), null);
		var indices = needTopology ? TerrainTopology.Triangulate(facts.Ball, token) : null;
		return new MapSurfaceData(TerrainFieldTexture.Build(facts, token), indices);
	}
}
