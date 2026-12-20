using System;
using System.Collections.Generic;
using System.Threading;

namespace World.Utils;

/// <summary>单消费者的有序命令队列，反向只保留最新的不可变结果。关闭后丢弃积压命令并冻结结果。</summary>
internal sealed class CommandMailbox<TCommand, TResult>(TResult initial)
	where TCommand : class
	where TResult : class
{
	readonly object _gate = new();
	readonly Queue<TCommand> _pending = new();
	volatile bool _closed;
	TResult _latest = initial;

	internal bool IsClosed => _closed;
	internal TResult ReadLatest() => Volatile.Read(ref _latest);

	internal void Post(TCommand command)
	{
		ArgumentNullException.ThrowIfNull(command);
		lock (_gate)
		{
			if (_closed) return;
			_pending.Enqueue(command);
			Monitor.Pulse(_gate);
		}
	}

	/// <summary>关闭时返回 false。超时也唤醒调用者，此时 command 为空。</summary>
	internal bool Wait(int timeoutMs, out TCommand command)
	{
		lock (_gate)
		{
			if (!_closed && _pending.Count == 0 && timeoutMs != 0) Monitor.Wait(_gate, timeoutMs);
			_pending.TryDequeue(out command);
			return !_closed;
		}
	}

	internal void Publish(TResult result)
	{
		lock (_gate)
		{
			if (!_closed) Volatile.Write(ref _latest, result);
		}
	}

	internal void Close()
	{
		lock (_gate)
		{
			_closed = true;
			_pending.Clear();
			Monitor.Pulse(_gate);
		}
	}
}
