using System;
using System.Collections.Generic;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>Owns the world mesh and injected layers, synchronizing them with facts and map modes.</summary>
public partial class WorldView : Node3D, IMapModeSource, IWorldFactsSource, IMapRenderTarget
{
	IWorldFactsSource _source;
	BallView _ballView;
	readonly List<MapLayerBinding> _layers = new();
	readonly SmoothTransition<MapZoomBlend> _surfaceBlend = new(MapZoomBlend.At(MapZoomLevel.Medium), MapZoomBlend.Interpolate);
	MapMode _requested;
	MapRenderScheduler _scheduler;
	internal IMapRenderStatusSource Rendering => _scheduler;
	WorldFacts IWorldFactsSource.Facts => Current?.Facts;
	public MapMode Current { get; private set; }
	public MapZoomController Zoom { get; } = new();
	public event Action Changed;
	internal event Action FactsChanged;
	bool _buildStarted;
	bool _initialReady;
	bool _stopped;
	int _initialChunks;

	[ExportGroup("LOD 与剔除")]
	[Export] public float LodNearRatio { get; set; } = 6f;
	[Export] public float BackfaceCullRatio { get; set; } = 3.0f;
	[Export(PropertyHint.Range, "0,2,0.01,or_greater,suffix:s")] public double ZoomTransitionSeconds { get; set; } = 0.25;

	public WorldPicker CreatePicker(Camera3D camera)
	{
		if (_ballView == null) throw new InvalidOperationException("World view has not begun building.");
		return new WorldPicker(_ballView, camera, this);
	}

	public void BeginBuild(IWorldFactsSource source, MapMode initialMode)
	{
		if (_buildStarted) return;
		if (source == null) throw new ArgumentNullException(nameof(source));
		if (initialMode == null) throw new ArgumentNullException(nameof(initialMode));
		var facts = source.Facts ?? throw new InvalidOperationException("World facts are not available.");
		_source = source;
		Zoom.Changed += ApplyZoom;
		_ballView = new BallView(facts.Ball, LodNearRatio, BackfaceCullRatio);
		AddChild(_ballView);
		_scheduler = new MapRenderScheduler(this);
		SetMode(initialMode);
		_buildStarted = true;
	}

	public bool StepBuild(double budgetMs)
	{
		if (_ballView == null || _stopped) return true;
		if (budgetMs > 0 && Current == null && IsInsideTree()) UpdateZoom(GetViewport().GetCamera3D());
		if (!_scheduler.Advance(new TimeBudget(budgetMs))) return false;
		_initialReady = true;
		return true;
	}

	void IMapRenderTarget.CancelPreparation()
	{
		_ballView.CancelPreparation();
		foreach (var binding in _layers)
			if (binding.Layer is IPreparedMapLayer prepared) prepared.CancelPreparation();
	}

	void IMapRenderTarget.PrepareSurface(MapMode mode, MapMode reusable)
	{
		_ballView.PrepareSurface(mode, reusable);
		if (Current == null) _initialChunks = _ballView.ChunkCount;
	}

	void IMapRenderTarget.WarmUpChunks(TimeBudget budget) => _ballView.WarmUpChunks(budget);

	bool IMapRenderTarget.TryCommitSurface(MapMode mode, TimeBudget budget)
	{
		if (!_ballView.TryApplySurface(mode, budget)) return false;
		bool firstSurface = Current == null;
		bool replaced = !firstSurface && !ReferenceEquals(Current.Facts, mode.Facts);
		if (firstSurface || Current.Layers != mode.Layers)
			_surfaceBlend.Reset(MapZoomBlend.At(Zoom.Current));
		_ballView.SetZoomBlend(_surfaceBlend.Value);
		Current = mode;
		foreach (var binding in _layers) BindLayer(binding);
		if (replaced) FactsChanged?.Invoke();
		Changed?.Invoke();
		return true;
	}

	bool IMapRenderTarget.AdvanceLayers(TimeBudget budget, double delta)
	{
		bool complete = true;
		foreach (var binding in _layers)
			complete &= binding.FinishPreparation(budget, delta, ZoomTransitionSeconds);
		return complete;
	}

	public float BuildProgress => (float)BuildStep / Math.Max(1, BuildTotal);
	public int BuildTotal => _ballView == null ? 0 : _initialChunks + 2;
	public int BuildStep => _initialReady ? BuildTotal : Current != null ? BuildTotal - 1
		: Math.Min(_initialChunks, _ballView?.UploadedChunks ?? 0);
	public string BuildStage => _initialReady ? "完成" : Current != null ? "准备叠加图层"
		: _requested?.Layers.Surface == MapSurfaceLayer.Terrain ? "准备自然地貌" : "准备专题图网格";

	public void SetHighlight(ulong? cellId) => _ballView?.HighlightCell(cellId);

	public void Rebake() => RequestSurface(forceRebake: true);

	void RequestSurface(bool forceRebake)
	{
		if (_ballView == null || _stopped) return;
		var facts = _source.Facts ?? throw new InvalidOperationException("World facts are not available.");
		_scheduler.Request(_requested.Capture(facts), forceRebake);
	}

	public void SetMode(MapMode mode)
	{
		if (mode == null) throw new ArgumentNullException(nameof(mode));
		_requested = mode;
		RequestSurface(forceRebake: false);
	}

	/// <summary>Registers a layer; node layers become direct children owned by this view.</summary>
	public void AddLayer(IMapLayer layer)
	{
		if (_stopped) throw new ObjectDisposedException(nameof(WorldView));
		if (layer == null) throw new ArgumentNullException(nameof(layer));
		if (OwnsLayer(layer)) return;
		foreach (var registered in _layers)
			if (registered.Layer.Overlay == layer.Overlay)
				throw new ArgumentException($"查看器已注册图层 {layer.Overlay}。", nameof(layer));
		if (layer is Node node)
		{
			if (node.GetParent() != null && node.GetParent() != this)
				throw new ArgumentException("A layer node must be unparented or already owned by this view.", nameof(layer));
			if (node.GetParent() == null) AddChild(node);
		}
		var binding = new MapLayerBinding(layer);
		_layers.Add(binding);
		if (Current != null) BindLayer(binding);
	}

	void BindLayer(MapLayerBinding binding)
	{
		if (binding.Layer is IScalarFieldLayer scalar) scalar.BindField(_ballView.ActiveField);
		binding.Bind(Current, Zoom.Current);
	}

	void ApplyZoom(MapZoomLevel zoom)
	{
		if (Current == null) return;
		_surfaceBlend.Retarget(MapZoomBlend.At(zoom));
		foreach (var binding in _layers) binding.ChangeZoom(zoom);
	}

	void AdvanceZoom(double delta)
	{
		if (_surfaceBlend.Advance(delta, Current.Layers.SurfaceRule.TransitionSeconds ?? ZoomTransitionSeconds))
			_ballView.SetZoomBlend(_surfaceBlend.Value);
	}

	internal bool OwnsLayer(IMapLayer layer) => _layers.Exists(binding => ReferenceEquals(binding.Layer, layer));

	public override void _ExitTree()
	{
		ReleaseResources();
		foreach (var binding in _layers)
			if (binding.Layer is not Node && binding.Layer is IDisposable disposable) disposable.Dispose();
		_layers.Clear();
	}

	internal void ReleaseResources()
	{
		if (_stopped) return;
		_stopped = true;
		Zoom.Changed -= ApplyZoom;
		_scheduler?.Stop();
		foreach (var binding in _layers)
		{
			if (binding.Layer is IScalarFieldLayer scalar) scalar.BindField(null);
			if (binding.Layer is IPreparedMapLayer prepared) prepared.ReleaseResources();
		}
		_ballView?.ReleaseResources();
	}

	void UpdateZoom(Camera3D camera)
	{
		if (camera == null) return;
		var eye = _ballView.ToLocal(camera.GetCameraTransform().Origin);
		Zoom.UpdateDistance(eye.Length(), _ballView.Ball.Radius);
	}

	public void UpdateVisibility(Camera3D camera, double delta)
	{
		if (!_initialReady || _stopped) return;
		UpdateZoom(camera);
		AdvanceZoom(delta);
		try { _scheduler.Advance(new TimeBudget(5.0), delta, allowWarmUp: true); }
		catch (Exception error) { GD.PushError($"[MAP] 画面更新失败：{error}"); }
		_ballView?.UpdateVisibility(camera);
		foreach (var binding in _layers) binding.Layer.UpdateCamera(camera);
	}
}
