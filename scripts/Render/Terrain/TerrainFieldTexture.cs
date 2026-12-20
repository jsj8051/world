using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using World.Logic;

namespace World.Render;

/// <summary>只生成格心像素，每格三个相邻纹素与地形 shader 对应。</summary>
internal static class TerrainFieldTexture
{
	const int TexelsPerCell = 3;
	const int ComponentsPerCell = TexelsPerCell * 4;

	internal static MapTextureData Build(WorldFacts facts, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		const int batch = 1024;
		int count = facts.Ball.CellIds.Length;
		var (columns, height) = MapTextureData.CellSize(count);
		int width = columns * TexelsPerCell;
		var pixels = new byte[width * height * 4 * sizeof(ushort)];
		var options = new ParallelOptions
		{
			CancellationToken = token,
			MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1)
		};
		Parallel.For(0, (count + batch - 1) / batch, options, block =>
		{
			Span<Half> values = MemoryMarshal.Cast<byte, Half>(pixels);
			int end = Math.Min((block + 1) * batch, count);
			for (int i = block * batch; i < end; i++)
				Pack(values.Slice(i * ComponentsPerCell, ComponentsPerCell), TerrainSample.Read(facts, i));
		});
		return new MapTextureData(width, height, pixels);
	}

	static void Pack(Span<Half> target, TerrainSample sample)
	{
		target[0] = (Half)sample.Pigment.R;
		target[1] = (Half)sample.Pigment.G;
		target[2] = (Half)sample.Pigment.B;
		target[3] = (Half)sample.Pigment.A;
		target[4] = (Half)sample.Height;
		target[5] = (Half)sample.Shore;
		target[6] = (Half)sample.Shade;
		target[7] = (Half)sample.Ruggedness;
		target[8] = (Half)sample.SummerTemperature;
		target[9] = (Half)sample.Moisture;
		target[10] = (Half)sample.RiverInfluence;
		target[11] = (Half)(sample.Lake ? 1 : 0);
	}
}
