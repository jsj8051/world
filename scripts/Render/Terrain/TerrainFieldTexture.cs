using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using World.Logic;

namespace World.Render;

/// <summary>同一张地表数据纹理反复写入已提交的世界帧。每个格心的三个相邻纹素与地形 shader 对应。</summary>
internal sealed class TerrainFieldTexture
{
	const int TexelsPerCell = 3;
	const int ComponentsPerCell = TexelsPerCell * 4;
	readonly byte[] _pixels;
	readonly int _width;
	readonly int _height;
	ImageTexture _texture;

	internal TerrainFieldTexture(int count)
	{
		int columns = (int)Math.Ceiling(Math.Sqrt(count));
		_width = columns * TexelsPerCell;
		_height = (count + columns - 1) / columns;
		_pixels = new byte[_width * _height * 4 * sizeof(ushort)];
	}

	internal ImageTexture Update(WorldFacts facts)
	{
		// 各线程只写自己负责的连续格段。Godot 资源始终由场景线程创建、更新。
		const int batch = 4096;
		int count = facts.Ball.CellIds.Length;
		Parallel.For(0, (count + batch - 1) / batch, block =>
		{
			Span<Half> values = MemoryMarshal.Cast<byte, Half>(_pixels);
			int end = Math.Min((block + 1) * batch, count);
			for (int i = block * batch; i < end; i++)
				Pack(values.Slice(i * ComponentsPerCell, ComponentsPerCell), TerrainSample.Read(facts, i));
		});
		using var image = Image.CreateFromData(_width, _height, false, Image.Format.Rgbah, _pixels);
		if (_texture == null) _texture = ImageTexture.CreateFromImage(image);
		else _texture.Update(image);
		return _texture;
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
