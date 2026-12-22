using System;
using Godot;

namespace World.Utils;

/// <summary>顺序写入 RGBA32F 纹理数组。直接使用设备时每页单独上传，其他后端保留图像交给引擎创建。</summary>
internal sealed class FloatTexturePages : IDisposable
{
	readonly int _width, _height, _count;
	readonly DeviceTexture _storage;
	readonly Godot.Collections.Array<Image> _images;
	int _next;

	internal TextureLayered Texture { get; private set; }

	internal FloatTexturePages(int width, int height, int count)
	{
		_width = width;
		_height = height;
		_count = count;
		// Godot 的 Texture2DArrayRD 要求至少两层。单页仍用 Texture2DArray，保持着色器采样类型一致。
		if (count > 1)
			_storage = DeviceTexture.TryCreate(width, height, RenderingDevice.DataFormat.R32G32B32A32Sfloat, count);
		if (_storage == null) _images = new Godot.Collections.Array<Image>();
	}

	internal void Append(byte[] pixels)
	{
		if (_next >= _count || pixels.Length != _width * _height * 16)
			throw new ArgumentException("纹理页数量或尺寸不匹配。", nameof(pixels));
		if (_storage != null) _storage.Update(pixels, _next);
		else _images.Add(Image.CreateFromData(_width, _height, false, Image.Format.Rgbaf, pixels));
		_next++;
	}

	internal void Finish()
	{
		if (_next != _count || Texture != null) throw new InvalidOperationException("纹理页未就绪或已提交。");
		if (_storage != null)
		{
			Texture = new Texture2DArrayRD { TextureRdRid = _storage.Storage };
			return;
		}
		var texture = new Texture2DArray();
		Texture = texture;
		var error = texture.CreateFromImages(_images);
		if (error != Error.Ok) throw new InvalidOperationException($"创建纹理数组失败，{error}");
		ReleaseImages();
	}

	void ReleaseImages()
	{
		if (_images == null) return;
		foreach (var image in _images) image.Dispose();
		_images.Clear();
	}

	public void Dispose()
	{
		ReleaseImages();
		Texture?.Dispose();
		Texture = null;
		_storage?.Dispose();
	}
}
