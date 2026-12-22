using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using World.Application.Storage;
using World.Data.Configuration;
using World.Utils;

namespace World.Infrastructure;

/// <summary>命名配置沿用严格的 JSON 格式。缺失文件表示空目录，损坏文件交由会话禁止覆盖。</summary>
internal sealed class FileProfileStore<TConfig> : IFileStorage<ProfileCatalog<TConfig>>
	where TConfig : ProfileSettings, new()
{
	static readonly JsonSerializerOptions Options = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = true,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
	};

	public ProfileCatalog<TConfig> Import(string path, IFileImportObserver observer = null,
		CancellationToken cancellation = default)
	{
		cancellation.ThrowIfCancellationRequested();
		string target = RootRelativePath.NormalizeAbsolute(path);
		if (!File.Exists(target)) return new();
		var catalog = JsonSerializer.Deserialize<ProfileCatalog<TConfig>>(File.ReadAllText(target), Options)
			?? throw new JsonException("配置目录不能是 null。");
		catalog.Validate();
		return catalog;
	}

	public void Export(string path, ProfileCatalog<TConfig> catalog)
	{
		ArgumentNullException.ThrowIfNull(catalog);
		catalog.Validate();
		AtomicTextFile.Write(path, JsonSerializer.Serialize(catalog, Options));
	}
}
