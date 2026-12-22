using System;
using System.Collections.Generic;
using World.Application.Components;
using World.Application.Configuration;
using World.Data.Configuration;

namespace World.Application.Pages;

/// <summary>配置页共享草稿、档案操作和状态行。输入控件和跳转由各自页面管理。</summary>
internal abstract class ConfigurationPageController<TConfig> : IProfileLibraryHost where TConfig : ProfileSettings, new()
{
	protected ConfigurationSession<TConfig> Session { get; }
	readonly string _appliedMessage;
	readonly string _loadedMessage;

	protected ConfigurationPageController(ConfigurationSession<TConfig> session, string appliedMessage, string loadedMessage)
	{
		Session = session ?? throw new ArgumentNullException(nameof(session));
		_appliedMessage = appliedMessage;
		_loadedMessage = loadedMessage;
		Status = session.LoadProblem ?? string.Empty;
		StatusIsError = Status.Length > 0;
	}

	internal event Action StateChanged;
	internal TConfig Draft => Session.Draft;
	internal string Status { get; private set; }
	internal bool StatusIsError { get; private set; }
	internal string ConfigState => HasUnappliedChanges ? "有未应用的修改" : "已应用";
	public bool HasUnappliedChanges => Session.HasUnappliedChanges;
	public Guid? SelectedProfileId => Session.SelectedProfileId;
	public IReadOnlyList<ProfileLibraryItem> Profiles => Session.Profiles;

	internal void Apply() => Run(Session.Apply, _appliedMessage);
	internal void ResetDraft() => Run(Session.ResetDraft, "已恢复默认，尚未应用。");
	public bool LoadProfile(Guid id) => Run(() => Session.Select(id), _loadedMessage);
	public void SaveProfile(string name, bool saveAsNew)
		=> Run(() => Session.Save(name, saveAsNew), "配置已长期保存，应用状态未改变。");

	public void RenameSelectedProfile(string name)
	{
		if (SelectedProfileId is Guid id) Run(() => Session.Rename(id, name), "配置已重命名。");
	}

	public void DeleteProfile(Guid id) => Run(() => Session.Delete(id), "命名配置已删除。");

	internal void ReportError(string message) => SetStatus(message, true);

	protected void NotifyChanged() => StateChanged?.Invoke();

	protected bool Run(Action action, string successMessage = null)
	{
		try { action(); }
		catch (Exception error)
		{
			ReportError(error.Message);
			return false;
		}
		if (successMessage == null) NotifyChanged();
		else SetStatus(successMessage, false);
		return true;
	}

	void SetStatus(string message, bool isError)
	{
		Status = message;
		StatusIsError = isError;
		NotifyChanged();
	}
}
