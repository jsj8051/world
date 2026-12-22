using System;
using System.Runtime.InteropServices;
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
		token.ThrowIfCancellationRequested();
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

	internal static MapTextureData ScalarField(ScalarSurfaceRule field, WorldFacts facts, int month, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		int count = facts.Ball.CellIds.Length;
		var (width, height) = CellSize(count);
		int stride = field.UseLandMask ? 2 : 1;
		var pixels = new byte[width * height * sizeof(float) * stride];
		var channels = MemoryMarshal.Cast<byte, float>(pixels);
		for (int i = 0; i < count; i++)
		{
			if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
			channels[stride * i] = field.LevelAt(facts, i, month);
			if (field.UseLandMask) channels[stride * i + 1] = facts.FinalLand[i] ? 1f : 0f;
		}
		return new MapTextureData(width, height, pixels);
	}
}

/// <summary>地形和连续标量表面共享同一份格心三角网，离散专题图使用分块网格。</summary>
internal sealed record MapSurfaceData(MapTextureData Texture, TerrainMeshData[] TerrainParts)
{
	internal static MapSurfaceData Prepare(MapMode mode, bool needTopology, CancellationToken token)
	{
		var facts = mode.Facts;
		var scalar = mode.Layers.SurfaceRule as ScalarSurfaceRule;
		if (scalar == null && mode.Layers.Surface != MapSurfaceLayer.Terrain)
			return new MapSurfaceData(MapTextureData.CellColors(mode, facts.Ball.CellIds.Length, token), null);
		var parts = needTopology ? TerrainMeshData.Build(facts.Ball, token) : null;
		if (scalar == null) return new MapSurfaceData(TerrainFieldTexture.Build(facts, token), parts);
		return new MapSurfaceData(MapTextureData.ScalarField(scalar, facts, mode.SelectedMonth, token), parts);
	}
}
