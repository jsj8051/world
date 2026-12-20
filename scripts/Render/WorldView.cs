using System;
using System.Collections.Generic;
using Godot;
using World.Logic;

namespace World.Render;

/// <summary>Owns the world mesh and injected layers, synchronizing them with facts and map modes.</summary>
public partial class WorldView : Node3D, IMapModeSource, IWorldFactsSource
{
	IWorldFactsSource _source;
	BallView _ballView;
	readonly List<IMapLayer> _layers = new();
	MapMode _requested;
	MapMode _pending;
	WorldFacts IWorldFactsSource.Facts => Current?.Facts;
	public MapMode Current { get; private set; }
	public event Action Changed;
	internal event Action FactsChanged;
	bool _buildStarted;
	bool _layersReady;
	bool _stopped;
	bool _warmingFailed;
	int _initialChunks;

	[ExportGroup("LOD 与剔除")]
	[Export] public float LodNearRatio { get; set; } = 6f;
	[Export] public float BackfaceCullRatio { get; set; } = 3.0f;

	public WorldPicker CreatePicker(Camera3D camera)
	{
		if (_ballView == null) throw new InvalidOperationException("World view has not begun building.");
		return new WorldPicker(_ballView, camera, this);
	}

	public void Build(IWorldFactsSource source, MapMode initialMode)
	{
		BeginBuild(source, initialMode);
		while (!StepBuild(1000)) System.Threading.Thread.Sleep(1);
	}

	public void BeginBuild(IWorldFactsSource source, MapMode initialMode)
	{
		if (_buildStarted) return;
		if (source == null) throw new ArgumentNullException(nameof(source));
		if (initialMode == null) throw new ArgumentNullException(nameof(initialMode));
		var facts = source.Facts ?? throw new InvalidOperationException("World facts are not available.");
		_source = source;
		_ballView = new BallView(facts.Ball, facts.HeightM, LodNearRatio, BackfaceCullRatio);
		AddChild(_ballView);
		SetMode(initialMode);
		_initialChunks = _ballView.ChunkCount;
		_buildStarted = true;
	}

	public bool StepBuild(double budgetMs)
	{
		if (_ballView == null || _stopped) return true;
		if (_pending != null && !TryApplySurface(budgetMs)) return false;
		if (!FinishLayers()) return false;
		_layersReady = true;
		return true;
	}

	bool TryApplySurface(double budgetMs)
	{
		if (!_ballView.TryApplySurface(_pending.Facts, _pending, budgetMs)) return false;
		bool replaced = Current != null && !ReferenceEquals(Current.Facts, _pending.Facts);
		Current = _pending;
		_pending = null;
		foreach (var layer in _layers) layer.SetContext(Current.Facts, Current);
		if (replaced) FactsChanged?.Invoke();
		Changed?.Invoke();
		return true;
	}

	bool FinishLayers()
	{
		bool complete = true;
		foreach (var layer in _layers)
			if (layer is IPreparedMapLayer prepared) complete &= prepared.FinishPreparation();
		return complete;
	}

	public float BuildProgress => (float)BuildStep / Math.Max(1, BuildTotal);
	public int BuildTotal => _ballView == null ? 0 : _initialChunks + 2;
	public int BuildStep => _layersReady ? BuildTotal : Current != null ? BuildTotal - 1
		: Math.Min(_initialChunks, _ballView?.UploadedChunks ?? 0);
	public string BuildStage => _layersReady ? "完成" : Current != null ? "准备叠加图层"
		: _pending is TerrainMode ? "准备自然地貌" : "准备专题图网格";

	public void SetHighlight(ulong? cellId) => _ballView?.HighlightCell(cellId);

	public void Rebake() => RefreshColors();

	public void RefreshColors()
	{
		if (_ballView == null || _stopped) return;
		var facts = _source.Facts ?? throw new InvalidOperationException("World facts are not available.");
		var next = _requested.Capture(facts);
		_ballView.PrepareSurface(facts, next);
		_pending = next;
	}

	public void SetMode(MapMode mode)
	{
		if (mode == null) throw new ArgumentNullException(nameof(mode));
		_requested = mode;
		RefreshColors();
	}

	/// <summary>Registers a layer; node layers become direct children owned by this view.</summary>
	public void AddLayer(IMapLayer layer)
	{
		if (layer == null) throw new ArgumentNullException(nameof(layer));
		if (_layers.Contains(layer)) return;
		if (layer is Node node)
		{
			if (node.GetParent() != null && node.GetParent() != this)
				throw new ArgumentException("A layer node must be unparented or already owned by this view.", nameof(layer));
			if (node.GetParent() == null) AddChild(node);
		}
		_layers.Add(layer);
		if (Current != null) layer.SetContext(Current.Facts, Current);
	}

	internal bool OwnsLayer(IMapLayer layer) => _layers.Contains(layer);

	public override void _ExitTree()
	{
		StopPreparing();
		foreach (var layer in _layers)
			if (layer is not Node && layer is IDisposable disposable) disposable.Dispose();
		_layers.Clear();
	}

	internal void StopPreparing()
	{
		if (_stopped) return;
		_stopped = true;
		_pending = null;
		_ballView?.StopPreparing();
		foreach (var layer in _layers)
			if (layer is IPreparedMapLayer prepared) prepared.StopPreparing();
	}

	public void UpdateVisibility(Camera3D camera)
	{
		if (!_layersReady || _stopped) return;
		try
		{
			if (_pending != null) TryApplySurface(5.0);
			else if (!_warmingFailed) _ballView.WarmUpChunks(2.0);
		}
		catch (Exception error)
		{
			if (_pending == null) _warmingFailed = true;
			_pending = null;
			GD.PushError($"[MAP] 画面更新失败：{error}");
		}
		try { FinishLayers(); }
		catch (Exception error) { GD.PushError($"[MAP] 叠加图层更新失败：{error}"); }
		_ballView?.UpdateVisibility(camera);
		foreach (var layer in _layers) layer.UpdateCamera(camera);
	}
}
