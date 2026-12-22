using System;
using System.Collections.Generic;
using System.Linq;
using World.Application.Components;
using World.Application.Storage;
using World.Data.Configuration;

namespace World.Application.Configuration;

/// <summary>跨页面配置会话。档案列表只公开名称与标识，编辑与应用各自持有独立副本。
/// 默认值已应用，编辑后需显式应用。</summary>
internal sealed class ConfigurationSession<TConfig> where TConfig : ProfileSettings, new()
{
	readonly FileSaveComponent<ProfileCatalog<TConfig>> _saver;
	readonly string _relativePath;
	readonly ConfigurationDraft<TConfig> _configuration;
	ProfileCatalog<TConfig> _catalog = new();
	internal TConfig Draft => _configuration.Draft;
	internal TConfig Applied => _configuration.Applied;
	internal bool HasUnappliedChanges => _configuration.HasUnappliedChanges;
	internal Guid? SelectedProfileId { get; private set; }
	internal IReadOnlyList<ProfileLibraryItem> Profiles { get; private set; } = Array.Empty<ProfileLibraryItem>();
	internal string LoadProblem { get; }

	/// <summary>从游戏根目录下的相对路径读取档案；损坏档案将禁止后续覆盖。</summary>
	/// <example><code>new ConfigurationSession&lt;TConfig&gt;(store, "userdata/configs/generation_profiles.json", gameRootDirectory);</code></example>
	internal ConfigurationSession(IFileStorage<ProfileCatalog<TConfig>> store, string relativePath, string gameRootDirectory)
	{
		var loader = new FileLoadComponent<ProfileCatalog<TConfig>>(store, gameRootDirectory);
		_saver = new FileSaveComponent<ProfileCatalog<TConfig>>(store, gameRootDirectory);
		if (string.IsNullOrWhiteSpace(relativePath)) throw new ArgumentException("配置相对路径不能为空。", nameof(relativePath));
		_relativePath = relativePath;
		_configuration = new ConfigurationDraft<TConfig>();
		try
		{
			var loaded = loader.Load(_relativePath) ?? throw new InvalidOperationException("配置目录为空。");
			loaded.Validate();
			UseCatalog(Copy(loaded));
		}
		catch (Exception e) { LoadProblem = $"配置目录加载失败，已禁止覆盖原文件：{e.Message}"; }
	}

	internal void Edit(TConfig config) => _configuration.Edit(config);

	internal void Apply() => _configuration.Apply();

	internal void Select(Guid id)
	{
		var profile = Find(id);
		_configuration.Edit(profile.Config);
		SelectedProfileId = id;
	}

	internal void Save(string name, bool saveAsNew = false)
	{
		EnsureWritable();
		var next = Copy(_catalog);
		var now = DateTimeOffset.UtcNow;
		NamedProfile<TConfig> profile;
		if (!saveAsNew && SelectedProfileId.HasValue)
		{
			profile = next.Profiles.Single(p => p.Id == SelectedProfileId.Value);
			profile.UpdatedUtc = now < profile.CreatedUtc ? profile.CreatedUtc : now;
		}
		else
		{
			profile = new NamedProfile<TConfig> { CreatedUtc = now, UpdatedUtc = now };
			next.Profiles.Add(profile);
		}
		profile.Name = name?.Trim();
		profile.Config = _configuration.Draft;
		Commit(next);
		SelectedProfileId = profile.Id;
	}

	internal void Rename(Guid id, string name)
	{
		EnsureWritable();
		Find(id);
		var next = Copy(_catalog);
		var profile = next.Profiles.Single(p => p.Id == id);
		profile.Name = name?.Trim();
		var now = DateTimeOffset.UtcNow;
		profile.UpdatedUtc = now < profile.CreatedUtc ? profile.CreatedUtc : now;
		Commit(next);
	}

	internal void Delete(Guid id)
	{
		EnsureWritable();
		Find(id);
		var next = Copy(_catalog);
		next.Profiles.RemoveAll(p => p.Id == id);
		Commit(next);
		if (SelectedProfileId == id) SelectedProfileId = null;
	}

	internal TConfig GetApplied() => _configuration.GetApplied();

	internal void ResetDraft()
	{
		_configuration.ResetDraft();
		SelectedProfileId = null;
	}

	NamedProfile<TConfig> Find(Guid id) => _catalog.Profiles.FirstOrDefault(p => p.Id == id)
		?? throw new ArgumentException("配置档案不存在。", nameof(id));

	void EnsureWritable()
	{
		if (LoadProblem != null) throw new InvalidOperationException(LoadProblem);
	}

	void Commit(ProfileCatalog<TConfig> next)
	{
		next.Validate();
		// 存储实现可能持有或修改传入对象，不能让它取得会话内部对象。
		_saver.Save(Copy(next), _relativePath);
		UseCatalog(next);
	}

	void UseCatalog(ProfileCatalog<TConfig> catalog)
	{
		_catalog = catalog;
		Profiles = catalog.Profiles.ConvertAll(profile => new ProfileLibraryItem(profile.Id, profile.Name)).AsReadOnly();
	}

	static NamedProfile<TConfig> Copy(NamedProfile<TConfig> p) => new()
	{
		Id = p.Id, Name = p.Name, CreatedUtc = p.CreatedUtc, UpdatedUtc = p.UpdatedUtc, Config = p.Config with { }
	};
	static ProfileCatalog<TConfig> Copy(ProfileCatalog<TConfig> c) => new()
	{
		SchemaVersion = c.SchemaVersion, Profiles = c.Profiles.Select(Copy).ToList()
	};
}
