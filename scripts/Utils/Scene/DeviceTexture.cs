using System;
using System.Runtime.CompilerServices;
using Godot;

namespace World.Utils;

/// <summary>可逐层写入的采样纹理。调用方在释放此存储前，先解除材质绑定并释放包装它的 Godot 纹理。</summary>
internal sealed class DeviceTexture : IDisposable
{
	readonly RenderingDevice _device;
	internal Rid Storage { get; private set; }

	// 解析 Godot 托管绑定不需要访问渲染设备，可以在后台准备数据时完成。
	internal static void PrepareBindings()
	{
		RuntimeHelpers.RunClassConstructor(typeof(RenderingServer).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(RenderingServerInstance).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(RenderingDevice).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(RDTextureFormat).TypeHandle);
		RuntimeHelpers.RunClassConstructor(typeof(RDTextureView).TypeHandle);
	}

	/// <summary>未指定层数时创建普通二维纹理，指定层数时创建纹理数组。</summary>
	internal static DeviceTexture TryCreate(int width, int height, RenderingDevice.DataFormat format, int? layers = null)
	{
		if (!RenderingServer.IsOnRenderThread()) return null;
		var device = RenderingServer.GetRenderingDevice();
		if (device == null) return null;
		using var description = new RDTextureFormat
		{
			TextureType = layers.HasValue ? RenderingDevice.TextureType.Type2DArray : RenderingDevice.TextureType.Type2D,
			Format = format,
			Width = (uint)width, Height = (uint)height, ArrayLayers = (uint)(layers ?? 1),
			UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit |
				RenderingDevice.TextureUsageBits.CanCopyFromBit
		};
		using var view = new RDTextureView();
		var storage = device.TextureCreate(description, view);
		if (!storage.IsValid) throw new InvalidOperationException("分配采样纹理失败。");
		return new DeviceTexture(device, storage);
	}

	DeviceTexture(RenderingDevice device, Rid storage)
	{
		_device = device;
		Storage = storage;
	}

	internal void Update(byte[] pixels, int layer = 0)
	{
		var error = _device.TextureUpdate(Storage, (uint)layer, pixels);
		if (error != Error.Ok) throw new InvalidOperationException($"写入纹理层 {layer} 失败，{error}");
	}

	public void Dispose()
	{
		if (!Storage.IsValid) return;
		_device.FreeRid(Storage);
		Storage = default;
	}
}
