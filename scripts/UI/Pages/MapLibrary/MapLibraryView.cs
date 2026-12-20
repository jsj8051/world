using System;
using System.Collections.Generic;
using Godot;
using World.Application.Civilization;
using World.Application.Components;
using World.Application.Storage;
using World.Data.Maps;
using World.UI.Components;
using World.Utils;

namespace World.UI.Pages;

/// <summary>
/// 地图库页面宿主：标题与返回按钮，内容交给 <see cref="MapCatalogPanel"/>。
/// 存档列表、选择与加载意图归 <see cref="MapCatalogController"/>；
/// 文明模式下同一组件改作「选一张地图进入文明演化配置」，不改浏览链路。
/// </summary>
public partial class MapLibraryView : Control, IMapCatalogActions
{
	[Export] public NodePath CatalogPath { get; set; }
	[Export] public NodePath BackButtonPath { get; set; }
	[Export] public NodePath TitlePath { get; set; }
	[Export] public bool CivilizationMode { get; set; }

	IGeographyMapCatalog _repository;
	IMapCatalogActions _actions;
	MapCatalogController _controller;
	MapCatalogPanel _catalog;

	internal static MapLibraryView Create(IGeographyMapCatalog repository = null, IMapCatalogActions actions = null,
		bool forCivilization = false)
	{
		var page = GD.Load<PackedScene>("res://scenes/pages/MapLibrary/MapLibraryPage.tscn").Instantiate<MapLibraryView>();
		page._repository = repository;
		page._actions = actions;
		page.CivilizationMode = forCivilization;
		return page;
	}

	/// <summary>注入测试或自定义存档库；默认使用游戏存档目录。</summary>
	internal void SetRepository(IGeographyMapCatalog repository)
		=> _repository = repository ?? throw new ArgumentNullException(nameof(repository));

	/// <summary>注入测试或自定义页面动作；默认由本页面处理导航。</summary>
	internal void SetActions(IMapCatalogActions actions) => _actions = actions;

	public override void _Ready()
	{
		_catalog = this.Require<MapCatalogPanel>(CatalogPath, nameof(CatalogPath));
		var back = this.Require<Button>(BackButtonPath, nameof(BackButtonPath));
		this.Require<Label>(TitlePath, nameof(TitlePath)).Text =
			CivilizationMode ? "选择地理地图 · 文明演化" : "地图库";

		_repository ??= World.Infrastructure.Maps.GameMapCatalog.CreateDefault();
		_controller = new MapCatalogController(_repository, _actions ?? this);
		back.Pressed += () => _controller.BackToMainMenu();
		_catalog.Bind(_controller);
		if (CivilizationMode) _catalog.SetOpenButtonText("下一步：文明演化");
		_controller.Refresh();
	}

	void IMapCatalogActions.BackToMainMenu()
		=> SceneReplacement.Replace(this, MainMenuView.Create());

	void IMapCatalogActions.LoadMap(string path)
	{
		if (_actions != null)
		{
			_actions.LoadMap(path);
			return;
		}
		if (CivilizationMode)
		{
			MapCatalogEntry? selected = _controller.SelectedEntry;
			if (selected is not MapCatalogEntry entry || entry.Status != MapProbeStatus.HeaderReadable) return;
			SceneReplacement.Replace(this,
				CivilizationConfigView.Create(CivilizationWorldSelection.Create(entry.FilePath, entry.Title)));
			return;
		}
		SceneReplacement.Replace(this, MapBrowsingHost.Create(_repository, path));
	}

	internal void ReportLoadFailure(string message) => _controller.ReportLoadFailure(message);

	public override void _ExitTree() => _controller = null;

	public override string[] _GetConfigurationWarnings()
	{
		var warnings = new List<string>();
		this.Check<MapCatalogPanel>(CatalogPath, nameof(CatalogPath), warnings);
		this.Check<Button>(BackButtonPath, nameof(BackButtonPath), warnings);
		this.Check<Label>(TitlePath, nameof(TitlePath), warnings);
		return warnings.ToArray();
	}
}
