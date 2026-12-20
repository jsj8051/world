using System;
using System.Collections.Generic;
using Godot;
using World.Application.Civilization;
using World.Application.Layers;
using World.Application.Pages;
using World.Data;
using World.Data.Civilization;
using World.Logic;
using World.UI.Components;
using World.Utils;

namespace World.UI.Pages;

/// <summary>
/// 文明演化页根：装配共用查看器、村庄图层的会话数据与演化面板；
/// 每帧读取最新快照并刷新读数，返回主界面。演化规则在逻辑层，页面只做绑定与转发。
/// </summary>
public partial class CivilizationEvolutionView : Node3D
{
	[ExportGroup("页面依赖（NodePath）")]
	[Export] public NodePath MapViewerPath { get; set; }
	[Export] public NodePath AppMenuPath { get; set; }
	[Export] public NodePath EvolutionPanelPath { get; set; }
	[Export] public NodePath MessageLabelPath { get; set; }

	IWorldFactsSource _world;
	Func<CivilizationFrame> _readLatest;
	CivilizationFrame _displayed;
	MapViewer _viewer;
	AppMenu _menu;
	EvolutionPanel _panel;
	Label _message;
	VillageLayerSource _villages;
	CivilizationEvolutionController _controller;
	MapLoadingView _assemblyLoading;
	bool _renderBuilding;

	/// <summary>接入已经启动的会话，页面不拥有模拟及其生命周期。</summary>
	internal static CivilizationEvolutionView Create(IWorldFactsSource world, CivilizationConnection connection)
	{
		ArgumentNullException.ThrowIfNull(world);
		ArgumentNullException.ThrowIfNull(connection);
		var page = GD.Load<PackedScene>("res://scenes/pages/CivilizationEvolution/CivilizationEvolutionPage.tscn")
			.Instantiate<CivilizationEvolutionView>();
		page._world = world;
		page._readLatest = connection.ReadLatest;
		page._controller = new CivilizationEvolutionController(connection.Post);
		return page;
	}

	public override void _Ready()
	{
		_viewer = this.Require<MapViewer>(MapViewerPath, nameof(MapViewerPath));
		_panel = this.Require<EvolutionPanel>(EvolutionPanelPath, nameof(EvolutionPanelPath));
		_message = this.Require<Label>(MessageLabelPath, nameof(MessageLabelPath));

		BindMenu();
		if (_world == null || _readLatest == null)
		{
			ShowMessage("文明演化页需要从文明配置页进入。");
			return;
		}
		try
		{
			_villages = new VillageLayerSource();
			_viewer.Configure(CivilizationMapViewerContent.Create(_world, _villages, _viewer.Presentation));
			_viewer.SetActive(true);
		}
		catch (Exception error)
		{
			_readLatest = null;
			GD.PushError($"[CIV] 装配失败：{error.Message}");
			ShowMessage($"文明演化启动失败：{error.Message}");
			return;
		}

		BindPanel();
		_panel.Show();
		RefreshFrame(_readLatest());

		_assemblyLoading = MapLoadingView.Create();
		AddChild(_assemblyLoading);
		_assemblyLoading.Begin();
		_assemblyLoading.ShowProgress(0, "正在装配文明地图");
		_renderBuilding = true;
	}

	public override void _Process(double delta)
	{
		if (_readLatest == null) return;
		RefreshFrame(_readLatest());
		if (_renderBuilding)
		{
			try
			{
				if (!_viewer.Presentation.StepBuild(8.0)) return;
			}
			catch (Exception error)
			{
				_readLatest = null;
				_viewer.ReleaseBindings();
				_panel.Hide();
				GD.PushError($"[CIV] 地图装配失败：{error}");
				ShowMessage($"文明地图装配失败：{error.Message}");
			}
			_renderBuilding = false;
			_assemblyLoading?.QueueFree();
			_assemblyLoading = null;
			if (_readLatest == null) return;
		}
		_viewer.Presentation.Tick(delta);
	}

	void RefreshFrame(CivilizationFrame frame)
	{
		if (ReferenceEquals(_displayed, frame)) return;
		_displayed = frame;
		_panel.SetStatus(frame.Status, false);
		_panel.SetFeedback(frame.Error, frame.Error != null);
		if (frame.Status == EvolutionControlStatus.Faulted) GD.PushError($"[CIV] {frame.Error}");
		CivilizationSnapshot snapshot = frame.Snapshot;
		if (snapshot == null)
		{
			_panel.SetReadout("—", frame.Status == EvolutionControlStatus.Faulted ? "村庄初始化失败" : "正在初始化村庄");
			return;
		}
		if (!_villages.Refresh(snapshot)) return;
		_panel.SetReadout($"第 {snapshot.Turn} 年", $"村庄 {snapshot.Villages.Count} · 人口 {snapshot.TotalPopulation:N0}");
		_viewer.Presentation.Selection.RefreshSelection();
	}

	void BindMenu()
	{
		if (AppMenuPath == null || AppMenuPath.IsEmpty) return;
		_menu = GetNodeOrNull<AppMenu>(AppMenuPath);
		if (_menu == null) return;
		_menu.Configure("菜单", new AppMenuItem("back", "返回主界面"));
		_menu.ItemPressed += OnMenuItemPressed;
	}

	void OnMenuItemPressed(string id)
	{
		if (id == "back") SceneReplacement.Replace(this, MainMenuView.Create());
	}

	void BindPanel()
	{
		_panel.PlayPressed += _controller.Play;
		_panel.PausePressed += _controller.Pause;
		_panel.StepPressed += _controller.Step;
		_panel.RecoverPressed += _controller.ConfirmFault;
		_panel.SeekRequested += _controller.Seek;
		_panel.SpeedChanged += _controller.SetSpeed;
	}

	void ShowMessage(string message)
	{
		if (_message == null) return;
		_message.Text = message;
		_message.Show();
	}

	public override void _ExitTree()
	{
		if (_panel != null && _controller != null)
		{
			_panel.PlayPressed -= _controller.Play;
			_panel.PausePressed -= _controller.Pause;
			_panel.StepPressed -= _controller.Step;
			_panel.RecoverPressed -= _controller.ConfirmFault;
			_panel.SeekRequested -= _controller.Seek;
			_panel.SpeedChanged -= _controller.SetSpeed;
		}
		if (_menu != null) _menu.ItemPressed -= OnMenuItemPressed;
		_viewer?.ReleaseBindings();
		_villages = null;
		_readLatest = null;
		_displayed = null;
		_controller = null;
	}

	/// <summary>校验页面依赖并汇总查看器的配置警告。</summary>
	public override string[] _GetConfigurationWarnings()
	{
		var warnings = new List<string>();
		this.Check<MapViewer>(MapViewerPath, nameof(MapViewerPath), warnings);
		this.Check<EvolutionPanel>(EvolutionPanelPath, nameof(EvolutionPanelPath), warnings);
		this.Check<Label>(MessageLabelPath, nameof(MessageLabelPath), warnings);
		if (AppMenuPath != null && !AppMenuPath.IsEmpty)
			this.Check<AppMenu>(AppMenuPath, nameof(AppMenuPath), warnings);
		return warnings.ToArray();
	}
}
