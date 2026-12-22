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
	Func<string, Node> _onFailed;
	string _importPath;

	internal static MapLoadingView Create()
		=> GD.Load<PackedScene>("res://scenes/pages/MapLoading/MapLoadingPage.tscn").Instantiate<MapLoadingView>();

	internal static MapLoadingView CreateGeneration(WorldGenerationFlow generation)
	{
		ArgumentNullException.ThrowIfNull(generation);
		var page = Create();
		page._generation = generation;
		page._onFailed = message => GenerationConfigView.Create(message);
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
		page._onFailed = onFailed ?? throw new ArgumentNullException(nameof(onFailed));
		return page;
	}

	public override void _Ready()
	{
		_status = GetNode<Label>("%Status");
		_progress = GetNode<LoadProgressBar>("%Progress");
		SetProcess(_browse != null || _generation != null);
		try
		{
			if (_browse != null)
			{
				BeginProgress("读取地图", "读取地图存档");
				_browse.Start(_importPath);
			}
			else if (_generation != null)
			{
				BeginProgress("地理地图生成", "正在生成地理地图");
				_generation.Start();
			}
		}
		catch (Exception error) { Fail(error.Message); }
	}

	internal void Begin()
	{
		_status.Text = "正在加载地图";
		_status.Show();
		_progress.Hide();
	}

	internal void BeginAssembly() => BeginProgress("装配地图", "准备地图画面");

	void BeginProgress(string title, string stage)
	{
		_status.Hide();
		_progress.Init(100, title);
		ShowProgress(0, stage);
	}

	public override void _Process(double delta)
	{
		try
		{
			if (_browse != null) TickImport();
			else if (_generation != null) TickGeneration();
		}
		catch (Exception error) { Fail(error.Message); }
	}

	void TickGeneration()
	{
		var outcome = _generation.Poll();
		if (outcome.State == LoadState.Running)
		{
			string stage = null;
			while (_generation.TryReadProgress(out WorkSignal signal))
				if (signal.Kind == WorkSignalKind.StageStarted) stage = signal.Stage;
			if (stage != null) ShowProgress(0, stage);
			return;
		}
		if (outcome.State == LoadState.Succeeded)
			Finish(GeneratedMapView.Create(outcome.Result));
		else Fail(outcome.Failure?.Message ?? "地图生成已取消。");
	}

	void TickImport()
	{
		var outcome = _browse.Poll();
		while (_browse.TryReadProgress(out WorkSignal signal))
		{
			if (signal.Kind == WorkSignalKind.JobCompleted) continue;
			int percent = signal.StageId == MapBrowseJob.FactsStage
				? 70 + ScaledPercent(signal, 25)
				: ScaledPercent(signal, 70);
			ShowProgress(Math.Min(percent, 95), signal.Stage);
		}
		if (outcome.State == LoadState.Running) return;
		if (outcome.State == LoadState.Succeeded)
			Finish(_importSucceeded(outcome.Result));
		else Fail(outcome.Failure?.Message ?? "地图加载已取消。");
	}

	void Fail(string message) => Finish(_onFailed(message));

	void Finish(Node next)
	{
		SetProcess(false);
		ReleaseOperation();
		SceneReplacement.Replace(this, next);
	}

	static int ScaledPercent(WorkSignal signal, int scale)
		=> signal.Total > 0 ? (int)Math.Min(scale, signal.Done * scale / signal.Total) : 0;

	public override void _ExitTree() => ReleaseOperation();

	void ReleaseOperation()
	{
		_generation?.Dispose();
		_generation = null;
		_browse?.Dispose();
		_browse = null;
	}

	internal void ShowProgress(int percent, string stage)
		=> _progress.Update(percent, stage, indeterminate: percent == 0);
}
