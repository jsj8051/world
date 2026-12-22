using System;
using System.Threading;
using System.Threading.Tasks;

namespace World.Utils;

/// <summary>由单个调用线程提交和领取结果。取消后成功返回的结果交给 discard，该回调可能在工作线程上执行。</summary>
internal sealed class LatestTask<T>(Action<T> discard = null) : IDisposable
{
	CancellationTokenSource _stop;
	Task<T> _work;

	internal bool Pending => _work != null;

	internal void Start(Func<CancellationToken, T> prepare)
	{
		ArgumentNullException.ThrowIfNull(prepare);
		Cancel();
		_stop = new CancellationTokenSource();
		var token = _stop.Token;
		_work = Task.Run(() => prepare(token), token);
	}

	internal bool TryTake(out T result)
	{
		result = default;
		if (_work?.IsCompleted != true) return false;
		var completed = _work;
		_work = null;
		_stop.Dispose();
		_stop = null;
		result = completed.GetAwaiter().GetResult();
		return true;
	}

	internal void Cancel()
	{
		if (_work == null) return;
		var stop = _stop;
		_stop = null;
		var retired = _work;
		_work = null;
		stop.Cancel();
		var release = discard;
		_ = retired.ContinueWith(task =>
		{
			stop.Dispose();
			if (task.IsCompletedSuccessfully) release?.Invoke(task.Result);
			else _ = task.Exception;
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
	}

	public void Dispose() => Cancel();
}
