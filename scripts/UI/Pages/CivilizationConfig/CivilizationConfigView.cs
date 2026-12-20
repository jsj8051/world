using System;
using Godot;
using World.Application.Civilization;
using World.Application.Components;
using World.Application.Loading;
using World.Application.Pages;
using World.Application.Storage;
using World.Data.Civilization;
using World.Data.Maps;
using World.Infrastructure;
using World.Infrastructure.Civilization;
using World.Infrastructure.Maps;
using World.Runtime;
using World.UI.Components;
using World.Utils;

namespace World.UI.Pages;

/// <summary>
/// 文明配置页：装配文明种子编辑器、已保存配置库与地理地图选择结果；
/// 开始演化时把「地图存档 + 已应用配置」交给加载页，再由加载页续接到文明演化页。
/// 页面只做绑定与转发，读档与演化逻辑在应用层。
/// </summary>
public partial class CivilizationConfigView : Control
{
	CivilizationConfigController _controller;
	ProfileLibraryController _profiles;
	ProfileLibraryPanel _profileLibrary;
	SpinBox _seed;
	Label _state;
	Label _status;
	Label _worldTitle;
	Label _worldPath;
	Button _chooseWorld;
	Button _startEvolution;
	CivilizationWorldSelection _selection;
	string _startFailure;
	bool _showing;

	internal static CivilizationConfigView Create(CivilizationWorldSelection selection = null)
	{
		var page = GD.Load<PackedScene>("res://scenes/pages/CivilizationConfig/CivilizationConfigPage.tscn")
			.Instantiate<CivilizationConfigView>();
		page._selection = selection;
		return page;
	}

	/// <summary>由加载页回退时显示启动失败原因；入树后转成状态行。</summary>
	internal void ReportStartFailure(string message) => _startFailure = message;

	public override void _Ready()
	{
		var editor = GetNode<TabContainer>("%Editor");
		editor.SetTabTitle(0, "基础");
		editor.SetTabTitle(1, "地理地图");
		_seed = editor.GetNode<SpinBox>("%Seed");
		_state = GetNode<Label>("%ConfigState");
		_status = GetNode<Label>("%Status");
		_worldTitle = editor.GetNode<Label>("%WorldTitle");
		_worldPath = editor.GetNode<Label>("%WorldPath");
		_chooseWorld = editor.GetNode<Button>("%ChooseWorld");
		_startEvolution = GetNode<Button>("%Generate");
		_profileLibrary = GetNode<ProfileLibraryPanel>("%ProfileLibrary");
		_controller = new CivilizationConfigController(new CivilizationConfigSession(
			new FileCivilizationProfileStore(), GamePaths.CivilizationProfilesPath, GamePaths.GameDirectory));
		_controller.StateChanged += Refresh;
		_profiles = new ProfileLibraryController(new ProfileLibraryHost(this, _controller));
		_profileLibrary.Bind(_profiles);
		_seed.ValueChanged += OnSeedChanged;
		editor.GetNode<Button>("%RandomSeed").Pressed += RandomizeSeed;
		GetNode<Button>("%Apply").Pressed += _controller.Apply;
		GetNode<Button>("%Reset").Pressed += ResetDraft;
		GetNode<Button>("%Save").Pressed += _profiles.RequestSave;
		GetNode<Button>("%SaveAs").Pressed += _profiles.RequestSaveAs;
		GetNode<Button>("%Back").Pressed += BackToMainMenu;
		_chooseWorld.Pressed += OpenMapSelection;
		_startEvolution.Pressed += StartEvolution;
		if (_startFailure != null) _controller.ReportError(_startFailure);
		Refresh();
	}

	void OnSeedChanged(double value)
	{
		if (!_showing) _controller.EditSeed((int)value);
	}

	void RandomizeSeed()
	{
		_controller.RandomizeSeed();
	}

	void ResetDraft()
	{
		_controller.ResetDraft();
		_profiles.Refresh();
	}

	bool UpdateDraft()
	{
		_controller.EditSeed((int)_seed.Value);
		return true;
	}

	void ShowDraft()
	{
		_showing = true;
		try { _seed.Value = _controller.Draft.Seed; }
		finally { _showing = false; }
	}

	void Refresh()
	{
		if (_controller == null || _state == null) return;
		ShowDraft();
		_state.Text = _controller.ConfigState;
		_status.Text = _controller.Status;
		_status.Modulate = _controller.StatusIsError ? new Color(0.62f, 0.09f, 0.07f) : Colors.White;
		GetNode<Button>("%Apply").Disabled = !_controller.HasUnappliedChanges;
		RefreshWorldSelection();
		_profiles?.Refresh();
	}

	void RefreshWorldSelection()
	{
		bool hasWorld = _selection != null;
		_worldTitle.Text = hasWorld ? _selection.Title : "尚未选择地理地图";
		_worldPath.Text = hasWorld ? _selection.FilePath : "请先从地图库选择一张地图。";
		_chooseWorld.Text = hasWorld ? "更换地图" : "从地图库选择";
		_startEvolution.Disabled = !hasWorld;
	}

	void OpenMapSelection()
		=> SceneReplacement.Replace(this, MapLibraryView.Create(forCivilization: true));

	void StartEvolution()
	{
		if (_selection == null)
		{
			_controller.ReportError("请先从地图库选择一张地理地图。");
			return;
		}
		if (_controller.HasUnappliedChanges) _controller.Apply();
		if (_controller.StatusIsError) return;

		CivilizationConfig config = _controller.Applied;
		CivilizationWorldSelection selection = _selection;
		_startEvolution.Disabled = true;
		var loader = new FileLoadComponent<GeographySnapshot>(new MapPackageFileStorage(), GamePaths.GameDirectory);
		var flow = new MapBrowseFlow(loader);
		var host = SimulationHost.From(this);
		SceneReplacement.Replace(this, MapLoadingView.CreateImport(flow, selection.FilePath,
			source => CivilizationEvolutionView.Create(source, host.StartCivilization(source, config)),
			message =>
			{
				host.EndSession();
				var page = Create(selection);
				page.ReportStartFailure(message);
				return page;
			}));
	}

	void BackToMainMenu() => SceneReplacement.Replace(this, MainMenuView.Create());

	public override void _ExitTree()
	{
		if (_controller != null) _controller.StateChanged -= Refresh;
	}

	sealed class ProfileLibraryHost : IProfileLibraryHost
	{
		readonly CivilizationConfigView _view;
		readonly CivilizationConfigController _controller;

		internal ProfileLibraryHost(CivilizationConfigView view, CivilizationConfigController controller)
		{
			_view = view ?? throw new ArgumentNullException(nameof(view));
			_controller = controller ?? throw new ArgumentNullException(nameof(controller));
		}

		public ProfileLibraryItem[] Profiles => _controller.Profiles;
		public Guid? SelectedProfileId => _controller.SelectedProfileId;
		public bool HasUnappliedChanges => _controller.HasUnappliedChanges;
		public bool TrySyncDraft() => _view.UpdateDraft();

		public ProfileSelectOutcome TrySelectProfile(Guid id)
		{
			if (!_view.UpdateDraft()) return ProfileSelectOutcome.Rejected;
			ProfileSelectOutcome outcome = _controller.TrySelectProfile(id);
			if (outcome == ProfileSelectOutcome.Selected) _view.ShowDraft();
			return outcome;
		}

		public void LoadProfile(Guid id)
		{
			_controller.LoadProfile(id);
			_view.ShowDraft();
		}

		public void SaveProfile(string name, bool saveAsNew) => _controller.SaveProfile(name, saveAsNew);
		public void RenameSelectedProfile(string name) => _controller.RenameSelectedProfile(name);
		public void DeleteProfile(Guid id) => _controller.DeleteProfile(id);
	}
}
