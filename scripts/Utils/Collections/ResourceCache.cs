using System;
using System.Collections.Generic;

namespace World.Utils;

/// <summary>少量闲置资源的有界缓存。取出时移交所有权，重新存入时成为最近使用项。</summary>
internal sealed class ResourceCache<TKey, TResource>(int capacity, long byteLimit) : IDisposable
	where TResource : class, IDisposable
{
	readonly LinkedList<(TKey Key, TResource Resource, long Bytes)> _idle = new();
	long _bytes;

	internal bool TryTake(TKey key, out TResource resource, out long bytes)
	{
		for (var node = _idle.First; node != null; node = node.Next)
		{
			if (!EqualityComparer<TKey>.Default.Equals(node.Value.Key, key)) continue;
			resource = node.Value.Resource;
			bytes = node.Value.Bytes;
			_idle.Remove(node);
			_bytes -= bytes;
			return true;
		}
		resource = null;
		bytes = 0;
		return false;
	}

	/// <summary>新资源开始分配前回收最久未用的资源，避免先分配再淘汰引起的峰值。</summary>
	internal void MakeRoom(long bytes)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(bytes);
		while (_idle.Count > 0 && (_idle.Count >= capacity || _bytes > byteLimit - bytes))
			ReleaseOldest();
	}

	internal void Store(TKey key, TResource resource, long bytes)
	{
		ArgumentNullException.ThrowIfNull(resource);
		ArgumentOutOfRangeException.ThrowIfNegative(bytes);
		if (TryTake(key, out var previous, out _) && !ReferenceEquals(previous, resource)) previous.Dispose();
		if (capacity <= 0 || bytes > byteLimit)
		{
			resource.Dispose();
			return;
		}
		MakeRoom(bytes);
		_idle.AddLast((key, resource, bytes));
		_bytes += bytes;
	}

	void ReleaseOldest()
	{
		var entry = _idle.First.Value;
		_idle.RemoveFirst();
		_bytes -= entry.Bytes;
		entry.Resource.Dispose();
	}

	internal void Clear()
	{
		while (_idle.Count > 0) ReleaseOldest();
	}

	public void Dispose() => Clear();
}
