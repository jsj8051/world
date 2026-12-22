using System;
using System.Collections.Generic;

namespace World.Application.Components;

internal enum ProfileNameOperation { Save, SaveAs, Rename }

internal readonly record struct ProfileNameDialogState(string Title, string InitialName);

internal enum ProfileConfirmationKind { Load, Delete }

internal readonly record struct ProfileConfirmationState(string Text, string OkText, ProfileConfirmationKind Kind, Guid ProfileId);

/// <summary>
/// 配置库组件的逻辑：列表选择、命名对话框与「载入/删除」确认流。
/// 档案操作交给页面控制器，编辑器通过回调同步和回填草稿。
/// </summary>
internal sealed class ProfileLibraryController
{
	readonly IProfileLibraryHost _host;
	readonly Func<bool> _trySyncDraft;
	readonly Action _showDraft;
	ProfileNameOperation? _nameOperation;

	/// <summary>列表、选中项、按钮可用性或对话框状态发生变化。</summary>
	internal event Action StateChanged;

	internal ProfileLibraryController(IProfileLibraryHost host, Func<bool> trySyncDraft, Action showDraft)
	{
		_host = host ?? throw new ArgumentNullException(nameof(host));
		_trySyncDraft = trySyncDraft ?? throw new ArgumentNullException(nameof(trySyncDraft));
		_showDraft = showDraft ?? throw new ArgumentNullException(nameof(showDraft));
	}

	internal IReadOnlyList<ProfileLibraryItem> Profiles => _host.Profiles;

	internal int SelectedIndex
	{
		get
		{
			Guid? selected = _host.SelectedProfileId;
			if (!selected.HasValue) return -1;
			var profiles = Profiles;
			for (int i = 0; i < profiles.Count; i++)
				if (profiles[i].Id == selected.Value) return i;
			return -1;
		}
	}

	internal bool HasSelection => _host.SelectedProfileId.HasValue;
	internal ProfileNameDialogState? NameDialog { get; private set; }
	internal ProfileConfirmationState? Confirmation { get; private set; }

	/// <summary>宿主侧列表或选中项可能已变化时，让视图重绘。</summary>
	internal void Refresh() => StateChanged?.Invoke();

	internal void Select(int index)
	{
		var profiles = Profiles;
		if (index < 0 || index >= profiles.Count) return;
		Guid id = profiles[index].Id;
		if (!_trySyncDraft())
		{
			// 列表已经响应点击，草稿校验失败时恢复原选中项。
			Refresh();
			return;
		}
		if (_host.HasUnappliedChanges)
			Confirmation = new ProfileConfirmationState(
				"载入此配置会替换当前未应用的修改，是否继续？", "载入", ProfileConfirmationKind.Load, id);
		else Load(id);
		StateChanged?.Invoke();
	}

	internal void RequestSave() => OpenNameDialog(ProfileNameOperation.Save);

	internal void RequestSaveAs() => OpenNameDialog(ProfileNameOperation.SaveAs);

	internal void RequestRename()
	{
		if (!HasSelection) return;
		OpenNameDialog(ProfileNameOperation.Rename);
	}

	internal void SubmitName(string name)
	{
		ProfileNameOperation? operation = _nameOperation;
		if (!operation.HasValue) return;
		_nameOperation = null;
		NameDialog = null;
		switch (operation.Value)
		{
			case ProfileNameOperation.Rename: _host.RenameSelectedProfile(name); break;
			case ProfileNameOperation.SaveAs: _host.SaveProfile(name, true); break;
			default: _host.SaveProfile(name, false); break;
		}
		StateChanged?.Invoke();
	}

	internal void CancelName()
	{
		if (!_nameOperation.HasValue && NameDialog == null) return;
		_nameOperation = null;
		NameDialog = null;
		StateChanged?.Invoke();
	}

	internal void RequestDelete()
	{
		Guid? id = _host.SelectedProfileId;
		if (!id.HasValue) return;
		Confirmation = new ProfileConfirmationState(
			"删除选中的命名配置？当前编辑值和已应用配置不会被删除。", "删除", ProfileConfirmationKind.Delete, id.Value);
		StateChanged?.Invoke();
	}

	internal void Confirm()
	{
		if (Confirmation is not { } pending) return;
		Confirmation = null;
		if (pending.Kind == ProfileConfirmationKind.Load) Load(pending.ProfileId);
		else _host.DeleteProfile(pending.ProfileId);
		StateChanged?.Invoke();
	}

	void Load(Guid id)
	{
		if (_host.LoadProfile(id)) _showDraft();
	}

	internal void CancelConfirm()
	{
		Confirmation = null;
		StateChanged?.Invoke();
	}

	void OpenNameDialog(ProfileNameOperation operation)
	{
		if (!_trySyncDraft()) return;
		if (operation == ProfileNameOperation.Rename && !HasSelection) return;
		_nameOperation = operation;
		string title = operation switch
		{
			ProfileNameOperation.Rename => "重命名配置",
			ProfileNameOperation.SaveAs => "另存配置",
			_ => "保存配置",
		};
		NameDialog = new ProfileNameDialogState(title, SelectedProfileName());
		StateChanged?.Invoke();
	}

	string SelectedProfileName()
	{
		Guid? selected = _host.SelectedProfileId;
		if (!selected.HasValue) return string.Empty;
		foreach (ProfileLibraryItem profile in Profiles)
			if (profile.Id == selected.Value) return profile.Name;
		return string.Empty;
	}
}
