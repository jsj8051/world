using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace World.Data.Maps;

internal static class MapPackageFormat
{
	public const string ManifestEntry = "manifest.json";
	public static readonly string[] ChannelNames =
		{ "continental_collision", "continental_arc", "oceanic_arc", "subduction", "continental_rift", "oceanic_ridge" };

	internal static string ChannelPrefix(int index) => "tectonics/tectonic_channel/" + ChannelNames[index] + "/";

	public static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = false,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
	};

	public static string Sha256(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

	public static MapStructureException Failure(MapIssueCode code, string location, string message, long? index = null)
		=> new(new MapIssue(code, location, index, message));

	public static GeographyManifest ReadManifest(ZipArchiveEntry entry, CancellationToken cancellation = default)
	{
		if (entry.Length < 0 || entry.Length > GeographyManifest.MaxManifestBytes)
			throw Failure(MapIssueCode.SizeLimit, entry.FullName, "The entry exceeds the configured size limit.");
		var bytes = new byte[checked((int)entry.Length)];
		ReadInto(entry, bytes, cancellation);
		// 在严格解析当前结构前检查版本，过期字段不会掩盖版本错误。
		using var document = JsonDocument.Parse(bytes);
		var root = document.RootElement;
		if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("schemaVersion", out var version)
			&& version.ValueKind == JsonValueKind.Number && version.TryGetInt32(out int number))
			MapStructure.Require(GeographyManifest.Supported(number), "manifest.schemaVersion",
				"无法读取地图文件。", MapIssueCode.UnsupportedVersion);
		var manifest = root.Deserialize<GeographyManifest>(JsonOptions)
			?? throw Failure(MapIssueCode.UnknownFormat, ManifestEntry, "The manifest is empty.");
		manifest.ValidateLayout();
		return manifest;
	}

	internal static void ReadInto(ZipArchiveEntry entry, Span<byte> destination, CancellationToken cancellation)
	{
		using Stream stream = entry.Open();
		while (!destination.IsEmpty)
		{
			cancellation.ThrowIfCancellationRequested();
			int read = stream.Read(destination[..Math.Min(destination.Length, 64 * 1024)]);
			if (read == 0)
				throw Failure(MapIssueCode.InvalidShape, entry.FullName, "The entry length does not match the archive directory.");
			destination = destination[read..];
		}
		if (stream.ReadByte() != -1)
			throw Failure(MapIssueCode.SizeLimit, entry.FullName, "The entry exceeds its declared size.");
	}

	public static void WriteEntry(ZipArchive archive, string path, ReadOnlySpan<byte> data)
	{
		ZipArchiveEntry entry = archive.CreateEntry(path, CompressionLevel.Fastest);
		using Stream stream = entry.Open();
		stream.Write(data);
	}

}
