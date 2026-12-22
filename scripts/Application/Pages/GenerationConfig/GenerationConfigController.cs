using System;
using World.Application.Configuration;
using World.Data.Generation;

namespace World.Application.Pages;

internal sealed class GenerationConfigController(ConfigurationSession<GenerationConfig> session,
	IGenerationConfigPageActions pageActions)
	: ConfigurationPageController<GenerationConfig>(session, "已应用，仅本次运行有效。", "已载入配置，请应用后生成。")
{
	GenerationConfig _pendingGeneration;
	bool _isVisible = true;

	internal bool IsStarting { get; private set; }
	internal bool UpdateDraft(GenerationConfig config) => Run(() => Session.Edit(config));

	internal bool PrepareGeneration()
	{
		if (!_isVisible || IsStarting) return false;
		return Run(() =>
		{
			if (pageActions == null) throw new InvalidOperationException("请从主界面进入配置页面。");
			_pendingGeneration = Session.GetApplied();
			IsStarting = true;
		}, "正在生成地图…");
	}

	internal void CommitGeneration()
	{
		if (!_isVisible || _pendingGeneration == null) return;
		GenerationConfig config = _pendingGeneration;
		_pendingGeneration = null;
		try { pageActions.StartGeneration(config); }
		catch (Exception error)
		{
			if (!_isVisible) return;
			IsStarting = false;
			ReportError(error.Message);
		}
	}

	internal void BackToMainMenu() => pageActions?.BackToMainMenu();

	internal void OnHidden()
	{
		if (!_isVisible) return;
		_isVisible = false;
		IsStarting = true;
		_pendingGeneration = null;
		NotifyChanged();
	}
}
