using System;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading;

namespace World.Data.Maps;

/// <summary>一个已校验的数据块。按清单类型直接解压到快照列，外部只能按相同类型取用。</summary>
internal sealed class DecodedMapBlock
{
	readonly object _column;
	internal MapBlockDescriptor Descriptor { get; }

	internal DecodedMapBlock(ZipArchiveEntry entry, MapBlockDescriptor block, CancellationToken cancellation)
	{
		// 描述符已验证形状、元素大小及单块上限，分配前再核对 ZIP 目录。
		if (entry.Length > GeographyManifest.MaxEntryBytes)
			throw MapPackageFormat.Failure(MapIssueCode.SizeLimit, block.Path, "The entry exceeds the configured size limit.");
		if (entry.Length != block.ByteLength)
			throw MapPackageFormat.Failure(MapIssueCode.InvalidShape, block.Path, "The block length differs from the manifest.");
		Descriptor = block;
		int count = checked((int)(block.ByteLength / MapBlockDescriptor.ElementSize(block.ElementType)));
		_column = block.ElementType switch
		{
			MapBlockElementType.U8 => Read<byte>(),
			MapBlockElementType.I32 => Read<int>(),
			MapBlockElementType.I64 => Read<long>(),
			MapBlockElementType.U64 => Read<ulong>(),
			MapBlockElementType.F32 => Read<float>(),
			MapBlockElementType.F64 => Read<double>(),
			_ => throw MapPackageFormat.Failure(MapIssueCode.InvalidValue, block.Path, "Unknown block element type."),
		};

		SnapshotArray<T> Read<T>() where T : unmanaged => new(count, destination =>
		{
			Span<byte> bytes = MemoryMarshal.AsBytes(destination);
			MapPackageFormat.ReadInto(entry, bytes, cancellation);
			cancellation.ThrowIfCancellationRequested();
			if (MapPackageFormat.Sha256(bytes) != block.Sha256)
				throw MapPackageFormat.Failure(MapIssueCode.ChecksumMismatch, block.Path, "The block checksum does not match.");
		});
	}

	internal SnapshotArray<T> Column<T>() where T : unmanaged
		=> _column as SnapshotArray<T> ?? throw MapPackageFormat.Failure(
			MapIssueCode.InvalidValue, Descriptor.Path, "The block element type is unexpected.");
}
