using System;
using System.Linq;
using World.Render;

namespace World.UI.Components;

/// <summary>按钮跟随玩家选择，标题和图例跟随已经提交的地图。折叠时也能看到准备进度。</summary>
public sealed class MapDockPresenter : IDisposable
{
	readonly MapDock _dock;
	readonly MapModeController _modes;
	readonly MapZoomController _zoom;
	readonly IMapRenderStatusSource _rendering;
	MapMode _displayed;
	MapLegend _legend;
	bool _disposed;

	public MapDockPresenter(MapDock dock, MapModeController modes, MapZoomController zoom, IMapRenderStatusSource rendering)
	{
		_dock = dock ?? throw new ArgumentNullException(nameof(dock));
		_modes = modes ?? throw new ArgumentNullException(nameof(modes));
		_zoom = zoom ?? throw new ArgumentNullException(nameof(zoom));
		_rendering = rendering ?? throw new ArgumentNullException(nameof(rendering));
		_dock.BindModes(_modes.Modes.Select(mode => mode.Name).ToArray());
		_dock.ModeSelected += _modes.SelectMode;
		_dock.ParameterSelected += _modes.SelectParameter;
		_dock.VariantSelected += _modes.SelectVariant;
		_modes.Changed += RefreshOptions;
		_zoom.Changed += UpdateLegend;
		_rendering.StatusChanged += RefreshStatus;
		RefreshOptions();
		UpdateLegend(_zoom.Current);
	}

	void RefreshOptions()
	{
		var mode = _modes.Current;
		var parameters = mode.ParameterOptions;
		var variants = mode.VariantOptions;
		_dock.SetOptions(_modes.CurrentIndex, mode.ParameterLabel, parameters, mode.ParameterIndex,
			mode.VariantLabel, variants, mode.VariantIndex);
	}

	void RefreshStatus()
	{
		if (_rendering.Status.Stage == MapRenderStage.Stopped) return;
		if (_rendering.Status.Displayed != _displayed) UpdateLegend(_zoom.Current);
		else UpdateSummary();
	}

	void UpdateLegend(MapZoomLevel level)
	{
		_displayed = _rendering.Status.Displayed;
		_legend = _displayed?.LegendAt(level);
		string zoom = level switch { MapZoomLevel.Near => "近景", MapZoomLevel.Far => "远景", _ => "中景" };
		_dock.SetHeading(_displayed == null ? "地图" : $"地图  /  {_displayed.DisplayName}", zoom, _legend);
		UpdateSummary();
	}

	void UpdateSummary()
	{
		var status = _rendering.Status;
		_dock.SetSummary(status.Stage switch
		{
			MapRenderStage.Queued or MapRenderStage.PreparingSurface => $"正在准备{status.Requested.DisplayName}…",
			MapRenderStage.PreparingLayers => $"正在绘制{status.Requested.Name}图层…",
			MapRenderStage.Failed => $"{status.Requested.DisplayName}加载失败，请切换地图后重试",
			_ => _legend?.Summary ?? ""
		});
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_modes.Changed -= RefreshOptions;
		_zoom.Changed -= UpdateLegend;
		_rendering.StatusChanged -= RefreshStatus;
		_dock.ModeSelected -= _modes.SelectMode;
		_dock.ParameterSelected -= _modes.SelectParameter;
		_dock.VariantSelected -= _modes.SelectVariant;
	}
}
