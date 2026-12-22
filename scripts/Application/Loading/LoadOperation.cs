using System;
using System.Collections.Concurrent;
using System.Threading;
using World.Data.Work;
using World.Utils;

namespace World.Application.Loading;

internal enum LoadState { Running, Succeeded, Failed, Abandoned }

internal readonly struct LoadOutcome<TResult> where TResult : class
{
	public LoadState State { get; }
	public TResult Result { get; }
	public LoadFailure Failure { get; }

	LoadOutcome(LoadState state, TResult result = null, LoadFailure failure = null)
		=> (State, Result, Failure) = (state, result, failure);

	public static LoadOutcome<TResult> Running => default;
	public static LoadOutcome<TResult> Abandoned => new(LoadState.Abandoned);
	public static LoadOutcome<TResult> Succeeded(TResult result)
		=> new(LoadState.Succeeded, result ?? throw new ArgumentNullException(nameof(result)));
	public static LoadOutcome<TResult> Failed(LoadFailure failure)
		=> new(LoadState.Failed, failure: failure ?? throw new ArgumentNullException(nameof(failure)));
}

/// <summary>一次加载由主线程启动和轮询。后台只上报进度，终态保留到页面释放。</summary>
internal abstract class LoadOperation<TResult> : IDisposable where TResult : class
{
	readonly ConcurrentQueue<WorkSignal> _progress = new();
	readonly LatestTask<TResult> _task = new();
	LoadOutcome<TResult>? _outcome;
	bool _disposed;

	public bool TryReadProgress(out WorkSignal signal) => _progress.TryDequeue(out signal);

	protected void StartJob(IWorkSignalSource job, Func<CancellationToken, TResult> run)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (_outcome.HasValue) throw new InvalidOperationException("加载任务只能启动一次。");
		_task.Start(token =>
		{
			token.ThrowIfCancellationRequested();
			job.Signal += _progress.Enqueue;
			try
			{
				var result = run(token);
				token.ThrowIfCancellationRequested();
				return result;
			}
			finally { job.Signal -= _progress.Enqueue; }
		});
		_outcome = LoadOutcome<TResult>.Running;
	}

	public LoadOutcome<TResult> Poll()
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		var current = _outcome ?? throw new InvalidOperationException("加载任务尚未启动。");
		if (current.State != LoadState.Running) return current;
		try
		{
			if (!_task.TryTake(out var result)) return current;
			_outcome = LoadOutcome<TResult>.Succeeded(result);
		}
		catch (OperationCanceledException) { _outcome = LoadOutcome<TResult>.Abandoned; }
		catch (Exception error)
		{
			var cause = error is AggregateException aggregate ? aggregate.GetBaseException() : error;
			_outcome = LoadOutcome<TResult>.Failed(DescribeFailure(cause));
		}
		return _outcome.Value;
	}

	protected abstract LoadFailure DescribeFailure(Exception error);

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_task.Dispose();
		_outcome = null;
	}
}
