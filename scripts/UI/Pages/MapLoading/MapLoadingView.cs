using System;
using Godot;
using World.Application.Loading;
using World.Data.Work;
using World.Logic;
using World.UI.Components;
using World.Utils;

namespace World.UI.Pages;

/// <summary>从开始读档到地图就绪，呈现同一条总进度。</summary>
public partial class MapLoadingView : CanvasLayer
{
	Label _status;
	LoadProgressBar _progress;
	WorldGenerationFlow _generation;
	IMapBrowseFlow _browse;
	Func<ImportedWorldFactsSource, Node> _importSucceeded;
	Func<string, Node> _importFailed;
	string _importPath;
	bool _generationMode;
	bool _importMode;

	internal static MapLoadingView Create()
		=> GD.Load<PackedScene>("res://scenes/pages/MapLoading/MapLoadingPage.tscn").Instantiate<MapLoadingView>();

	internal static MapLoadingView CreateGeneration(WorldGenerationFlow generation)
	{
		ArgumentNullException.ThrowIfNull(generation);
		var page = Create();
		page._generation = generation;
		page._generationMode = true;
		return page;
	}

	/// <summary>
	/// 从地图存档进入后续页面：读包、装配世界事实，成功后把事实来源交给 <paramref name="onSucceeded"/> 建页，
	/// 失败交给 <paramref name="onFailed"/> 建页。加载页不认识后续页面的类型。
	/// </summary>
	internal static MapLoadingView CreateImport(IMapBrowseFlow browse, string path,
		Func<ImportedWorldFactsSource, Node> onSucceeded, Func<string, Node> onFailed)
	{
		ArgumentNullException.ThrowIfNull(browse);
		if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("地图路径不能为空。", nameof(path));
		var page = Create();
		page._browse = browse;
		page._importPath = path;
		page._importSucceeded = onSucceeded ?? throw new ArgumentNullException(nameof(onSucceeded));
		page._importFailed = onFailed ?? throw new ArgumentNullException(nameof(onFailed));
		page._importMode = true;
		return page;
	}

	public override void _Ready()
	{
		_status = GetNode<Label>("%Status");
		_progress = GetNode<LoadProgressBar>("%Progress");
		if (_importMode)
		{
			try { BeginImport(); }
			catch (Exception error) { FailImport(error.Message); }
			return;
		}
		if (_generationMode)
		{
			try { BeginGeneration(); }
			catch (Exception error)
			{
				_generation?.Dispose();
				_generation = null;
				SceneReplacement.Replace(this, GenerationConfigView.Create(error.Message));
			}
		}
	}

	internal void Begin()
	{
		_generationMode = false;
		_importMode = false;
		_status.Text = "正在加载地图";
		_status.Show();
		_progress.Hide();
	}

	void BeginGeneration()
	{
		_status.Hide();
		_progress.Init(100, "地理地图生成");
		ShowProgress(0, "正在生成地理地图");
		_generation.Start();
		SetProcess(true);
	}

	internal void BeginAssembly()
	{
		_status.Hide();
		_progress.Init(100, "装配地图");
		ShowProgress(0, "准备地图画面");
	}

	void BeginImport()
	{
		_status.Hide();
		_progress.Init(100, "读取地图");
		ShowProgress(0, "读取地图存档");
		_browse.Start(_importPath);
		SetProcess(true);
	}

	public override void _Process(double delta)
	{
		if (_importMode)
		{
			TickImport();
			return;
		}
		if (!_generationMode || _generation == null) return;
		try
		{
			WorldGenerationOutcome outcome = _generation.Poll();
			if (outcome.State == WorldGenerationState.Running)
			{
				string stage = null;
				while (_generation.TryReadProgress(out WorkSignal signal))
					if (signal.Kind == WorkSignalKind.StageStarted) stage = signal.Stage;
				if (stage != null) ShowProgress(0, stage);
				return;
			}
			_generation.Dispose();
			_generation = null;
			_generationMode = false;
			if (outcome.State == WorldGenerationState.Succeeded)
			{
				SceneReplacement.Replace(this, GeneratedMapView.Create(outcome.Result));
				return;
			}
			SceneReplacement.Replace(this, GenerationConfigView.Create(outcome.Failure?.Message ?? "地图生成已取消。"));
		}
		catch (Exception error)
		{
			_generation?.Dispose();
			_generation = null;
			SceneReplacement.Replace(this, GenerationConfigView.Create(error.Message));
		}
	}

	void TickImport()
	{
		try
		{
			BrowseOutcome outcome = _browse.Poll();
			while (_browse.TryReadProgress(out WorkSignal signal))
			{
				if (signal.Kind == WorkSignalKind.JobCompleted) continue;
				int percent = signal.StageId == MapBrowseJob.FactsStage
					? 70 + ScaledPercent(signal, 25)
					: ScaledPercent(signal, 70);
				ShowProgress(Math.Min(percent, 95), signal.Stage);
			}
			if (outcome.State == BrowseState.Running) return;

			_browse.Dispose();
			_browse = null;
			_importMode = false;
			if (outcome.State == BrowseState.Failed)
			{
				FailImport(outcome.Failure.Message);
				return;
			}
			if (outcome.State == BrowseState.Abandoned)
			{
				FailImport("地图加载已取消。");
				return;
			}
			SceneReplacement.Replace(this, _importSucceeded(outcome.Source));
		}
		catch (Exception error)
		{
			_browse?.Dispose();
			_browse = null;
			_importMode = false;
			FailImport(error.Message);
		}
	}

	void FailImport(string message)
	{
		_importMode = false;
		SceneReplacement.Replace(this, _importFailed(message));
	}

	static int ScaledPercent(WorkSignal signal, int scale)
		=> signal.Total > 0 ? (int)Math.Min(scale, signal.Done * scale / signal.Total) : 0;

	public override void _ExitTree()
	{
		_generation?.Dispose();
		_generation = null;
		_browse?.Dispose();
		_browse = null;
	}

	internal void ShowProgress(int percent, string stage)
		=> _progress.Update(percent, stage, indeterminate: percent == 0);
}
