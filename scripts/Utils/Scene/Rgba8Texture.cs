using System;
using Godot;

namespace World.Utils;

/// <summary>尺寸固定的 RGBA8 纹理。直接写入设备时无须为每次更新构造 Image。</summary>
internal sealed class Rgba8Texture : IDisposable
{
	readonly int _width, _height;
	readonly DeviceTexture _storage;
	internal Texture2D Texture { get; private set; }

	internal Rgba8Texture(int width, int height, byte[] pixels)
	{
		_width = width;
		_height = height;
		_storage = DeviceTexture.TryCreate(width, height, RenderingDevice.DataFormat.R8G8B8A8Unorm);
		try
		{
			Update(pixels);
			if (_storage != null) Texture = new Texture2Drd { TextureRdRid = _storage.Storage };
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	internal void Update(byte[] pixels)
	{
		if (pixels.Length != _width * _height * 4) throw new ArgumentException("RGBA8 纹理尺寸不匹配。", nameof(pixels));
		if (_storage != null)
		{
			_storage.Update(pixels);
			return;
		}
		using var image = Image.CreateFromData(_width, _height, false, Image.Format.Rgba8, pixels);
		if (Texture == null) Texture = ImageTexture.CreateFromImage(image);
		else ((ImageTexture)Texture).Update(image);
	}

	public void Dispose()
	{
		Texture?.Dispose();
		Texture = null;
		_storage?.Dispose();
	}
}
