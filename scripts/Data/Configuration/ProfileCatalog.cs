using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace World.Data.Configuration;

/// <summary>配置值由标量组成。草稿、已应用值和存档各自持有独立副本。</summary>
public abstract record ProfileSettings
{
	public abstract void Validate();
}

/// <summary>带名称的长期配置档案；配置值嵌入档案，副本隔离由使用方负责。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class NamedProfile<TConfig> where TConfig : ProfileSettings, new()
{
	public const int MaximumNameLength = 40;

	[JsonRequired] public Guid Id { get; set; } = Guid.NewGuid();
	[JsonRequired] public string Name { get; set; } = "";
	[JsonRequired] public DateTimeOffset CreatedUtc { get; set; }
	[JsonRequired] public DateTimeOffset UpdatedUtc { get; set; }
	[JsonRequired] public TConfig Config { get; set; } = new();

	public void Validate()
	{
		if (Id == Guid.Empty) throw new ArgumentException("配置档案 ID 不能为空。", nameof(Id));
		string normalizedName = Name?.Trim();
		if (string.IsNullOrEmpty(normalizedName) || normalizedName.Length > MaximumNameLength)
			throw new ArgumentException($"配置名称去除首尾空白后必须为 1 到 {MaximumNameLength} 个字符。", nameof(Name));
		if (CreatedUtc.Offset != TimeSpan.Zero || UpdatedUtc.Offset != TimeSpan.Zero)
			throw new ArgumentException("配置档案时间必须使用 UTC。", nameof(CreatedUtc));
		if (UpdatedUtc < CreatedUtc)
			throw new ArgumentException("更新时间不能早于创建时间。", nameof(UpdatedUtc));
		if (Config == null) throw new ArgumentException("配置内容不能为空。", nameof(Config));
		Config.Validate();
	}
}

/// <summary>版本化的命名配置集合；仅定义数据形状与集合不变量。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ProfileCatalog<TConfig> where TConfig : ProfileSettings, new()
{
	public const int CurrentSchemaVersion = 1;
	[JsonRequired] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
	[JsonRequired] public List<NamedProfile<TConfig>> Profiles { get; set; } = new();

	public void Validate()
	{
		if (SchemaVersion != CurrentSchemaVersion)
			throw new ArgumentOutOfRangeException(nameof(SchemaVersion), SchemaVersion,
				$"不支持配置目录版本 {SchemaVersion}，当前版本为 {CurrentSchemaVersion}。");
		if (Profiles == null) throw new ArgumentException("配置档案列表不能为空。", nameof(Profiles));

		var ids = new HashSet<Guid>();
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var profile in Profiles)
		{
			if (profile == null) throw new ArgumentException("配置档案列表不能包含空项。", nameof(Profiles));
			profile.Validate();
			if (!ids.Add(profile.Id)) throw new ArgumentException($"配置档案 ID 重复：{profile.Id}。", nameof(Profiles));
			if (!names.Add(profile.Name.Trim())) throw new ArgumentException($"配置名称重复：{profile.Name.Trim()}。", nameof(Profiles));
		}
	}
}
