using System;
using Godot;
using World.Application.Export;
using World.Application.Geography;
using World.Application.Loading;
using World.Infrastructure;
using World.Infrastructure.Export;
using World.Infrastructure.Maps;
using World.UI.Components;
using World.Utils;

namespace World.UI.Pages;

/// <summary>把已生成的地图装入查看器，画面完成后开放保存、图片导出和返回。</summary>
public partial class GeneratedMapView : Node3D
{
	WorldGenerationResult _map;
	MapViewer _viewer;
	MapLoadingView _loading;
	AppMenu _menu;
	AppStatusBar _status;
	TerrainMapExport _image;

	internal static GeneratedMapView Create(WorldGenerationResult map)
	{
		ArgumentNullException.ThrowIfNull(map);
		var page = GD.Load<PackedScene>("res://scenes/pages/GeneratedMap/GeneratedMapPage.tscn")
			.Instantiate<GeneratedMapView>();
		page._map = map;
		return page;
	}

	public override void _Ready()
	{
		try
		{
			if (_map == null) throw new InvalidOperationException("请先生成地理地图。");
			_loading = GetNode<MapLoadingView>("MapLoading");
			_loading.BeginAssembly();
			_status = GetNode<AppStatusBar>("AppStatusBar");
			GetNode<Label>("TopBar/Title").Text = $"地理地图 · 种子 {_map.Seed}";
			_menu = GetNode<AppMenu>("AppMenu");
			_menu.Configure("菜单",
				new AppMenuItem("save_map", "保存地图"),
				new AppMenuItem("export_image", "导出图片"),
				new AppMenuItem("back", "返回主界面"));
			_menu.ItemPressed += OnMenuItemPressed;
			_viewer = GetNode<MapViewer>("MapViewer");
			_viewer.SetActive(false);
			_viewer.Configure(GeographyMapViewerContent.Create(_map.Source));
		}
		catch (Exception error) { FailAssembly(error); }
	}

	public override void _Process(double delta)
	{
		if (_loading == null)
		{
			_viewer.Presentation.Tick(delta);
			return;
		}
		try
		{
			var presentation = _viewer.Presentation;
			if (!presentation.StepBuild(8.0))
			{
				_loading.ShowProgress((int)(presentation.BuildProgress * 100), presentation.BuildStage);
				return;
			}
			_image = new TerrainMapExport(_map.Source, presentation.Modes.Modes, new PngMapImageWriter());
			_viewer.SetActive(true);
			_menu.Visible = true;
			_loading.QueueFree();
			_loading = null;
		}
		catch (Exception error) { FailAssembly(error); }
	}

	void FailAssembly(Exception error)
	{
		SetProcess(false);
		GD.PushError($"[MAP] 地图装配失败：{error}");
		SceneReplacement.Replace(this, GenerationConfigView.Create(error.GetBaseException().Message));
	}

	void OnMenuItemPressed(string id)
	{
		switch (id)
		{
			case "save_map":
				WriteFile("保存地图", () => GeneratedMapStorage.Save(_map, GamePaths.GameDirectory));
				break;
			case "export_image": WriteFile("导出图片", _image.Export); break;
			case "back": SceneReplacement.Replace(this, MainMenuView.Create()); break;
		}
	}

	void WriteFile(string action, Func<string> write)
	{
		try { _status.Notify($"{action}成功：{write()}"); }
		catch (Exception error) { _status.Notify($"{action}失败：{error.Message}"); }
	}

	public override void _UnhandledInput(InputEvent input)
	{
		if (_image == null || !MapExportShortcut.Matches(input)) return;
		WriteFile("导出图片", _image.Export);
		GetViewport().SetInputAsHandled();
	}

	public override void _ExitTree()
	{
		if (_menu != null) _menu.ItemPressed -= OnMenuItemPressed;
	}
}
