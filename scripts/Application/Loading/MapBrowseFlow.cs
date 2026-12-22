using System;
using System.Threading;
using World.Application.Storage;
using World.Data;
using World.Data.Maps;
using World.Data.Work;
using World.Logic;

namespace World.Application.Loading;

/// <summary>一次地图浏览的流水线：后台读包/解码/装配事实，主线程轮询结果；取消由自己的令牌收起。</summary>
internal interface IMapBrowseFlow : IDisposable
{
	void Start(string path);
	LoadOutcome<ImportedWorldFactsSource> Poll();
	bool TryReadProgress(out WorkSignal signal);
}

internal sealed class MapBrowseFlow : LoadOperation<ImportedWorldFactsSource>, IMapBrowseFlow
{
	readonly FileLoadComponent<GeographySnapshot> _mapLoader;
	readonly AlgorithmChoice _viewingRule;

	internal MapBrowseFlow(FileLoadComponent<GeographySnapshot> mapLoader, AlgorithmChoice viewingRule = null)
	{
		_mapLoader = mapLoader ?? throw new ArgumentNullException(nameof(mapLoader));
		_viewingRule = viewingRule;
	}

	public void Start(string path)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(path);
		var job = new MapBrowseJob(_mapLoader, _viewingRule);
		StartJob(job, token => job.Run(path, token));
	}

	protected override LoadFailure DescribeFailure(Exception error)
		=> error is MapStructureException map
			? new LoadFailure(map.Issue.Code.ToString(), map.Issue.Location ?? "加载地图", map.Issue.Message)
			: new LoadFailure("LoadError", "加载地图", error.Message);
}

/// <summary>浏览加载的纯数据 Job：读包/校验/解码 + 世界事实装配，只发领域信号。</summary>
internal sealed class MapBrowseJob : IWorkSignalSource
{
	internal const string DecodeStage = "decode";
	internal const string FactsStage = "facts";

	readonly FileLoadComponent<GeographySnapshot> _mapLoader;
	readonly AlgorithmChoice _viewingRule;

	internal MapBrowseJob(FileLoadComponent<GeographySnapshot> mapLoader, AlgorithmChoice viewingRule = null)
	{
		_mapLoader = mapLoader ?? throw new ArgumentNullException(nameof(mapLoader));
		_viewingRule = viewingRule;
	}

	public event Action<WorkSignal> Signal;

	internal ImportedWorldFactsSource Run(string path, CancellationToken token)
	{
		Signal?.Invoke(WorkSignal.Started(DecodeStage, "读取地图存档"));
		GeographySnapshot snapshot = _mapLoader.Load(path, new DecodeProgress(this), token);

		token.ThrowIfCancellationRequested();
		Signal?.Invoke(WorkSignal.Started(FactsStage, "装配世界事实"));
		ImportedWorldFactsSource source = ImportedWorldFactsFactory.Build(snapshot, token, _viewingRule);
		token.ThrowIfCancellationRequested();
		Signal?.Invoke(WorkSignal.Unit(FactsStage, "世界事实就绪", 1, 1));
		token.ThrowIfCancellationRequested();
		Signal?.Invoke(WorkSignal.Finished());
		token.ThrowIfCancellationRequested();
		return source;
	}

	sealed class DecodeProgress : IFileImportObserver
	{
		readonly MapBrowseJob _job;
		internal DecodeProgress(MapBrowseJob job) => _job = job;

		public void Report(int completed, int total)
			=> _job.Signal?.Invoke(WorkSignal.Unit(DecodeStage, "解码地图存档", completed, total));
	}
}
