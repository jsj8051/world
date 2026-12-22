using System;
using System.Collections.Generic;
using System.Threading;

namespace World.Utils;

/// <summary>单一消费者按顺序同步借用数据。回调结束后不得保留批次中的数组。</summary>
internal interface IBatchSource<T> : IDisposable
{
	bool Complete { get; }
	bool TryConsume(Action<T> consume);
}

internal sealed class ReadyBatches<T>(T[] batches) : IBatchSource<T> where T : class
{
	int _next;
	public bool Complete => _next == batches.Length;

	public bool TryConsume(Action<T> consume)
	{
		if (Complete) return false;
		consume(batches[_next]);
		batches[_next++] = null;
		return true;
	}

	public void Dispose() { }
}

/// <summary>固定数量的工作区按提交顺序交付。只在消费结束后调度下一个写入，取消时不阻塞调用线程。</summary>
internal sealed class PrefetchedBatches<T> : IBatchSource<T> where T : class
{
	readonly Queue<LatestTask<T>> _pending = new();
	readonly Func<int, T, CancellationToken, T> _prepare;
	readonly int _count;
	int _next;

	internal PrefetchedBatches(int count, int capacity, Func<int, T, CancellationToken, T> prepare)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(count);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
		ArgumentNullException.ThrowIfNull(prepare);
		_count = count;
		_prepare = prepare;
		for (int i = 0; i < Math.Min(count, capacity); i++) Schedule(new LatestTask<T>(), null);
	}

	void Schedule(LatestTask<T> slot, T buffer)
	{
		int index = _next++;
		slot.Start(token => _prepare(index, buffer, token));
		_pending.Enqueue(slot);
	}

	public bool Complete => _pending.Count == 0;

	public bool TryConsume(Action<T> consume)
	{
		if (!_pending.TryPeek(out var slot) || !slot.TryTake(out var data)) return false;
		_pending.Dequeue();
		consume(data);
		if (_next < _count) Schedule(slot, data);
		return true;
	}

	public void Dispose()
	{
		while (_pending.TryDequeue(out var slot)) slot.Dispose();
	}
}
