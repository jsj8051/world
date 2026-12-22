using System;
using System.Threading;
using Godot;
using World.Utils;

namespace World.Render;

/// <summary>查看器的流场图层在场景线程交接一份闲置工作区。重叠请求各自持有独立数组。</summary>
internal sealed class FlowWorkspaceCache
{
	FlowWorkspace _idle;

	internal FlowWorkspace Take()
	{
		var workspace = _idle;
		_idle = null;
		return workspace ?? new FlowWorkspace();
	}

	internal void Return(FlowWorkspace workspace) => _idle ??= workspace;
	internal void Clear() => _idle = null;
}

/// <summary>同一球壳的流线计算暂存区。独占积分，多页并行读取。场景线程仅启动或取消任务。</summary>
internal sealed class FlowWorkspace
{
	const int PrefetchCount = 3;
	readonly object _gate = new();
	int _packing;
	readonly FlowMeshBuffer[] _pages = new FlowMeshBuffer[PrefetchCount];
	FlowPoint[][] _paths = [];
	float[] _windStrength;

	internal Vector3[] Directions { get; private set; }
	internal Vector3[] FirstPass { get; private set; }
	internal float[] Speed { get; private set; }
	internal bool[] Marks { get; private set; }
	internal float[] WindStrength => _windStrength ??= new float[Speed.Length];

	// 旧请求取消后，其最后几个打包回调可能还在读取采样点。只有后台新请求需要等待。
	internal FlowMeshPlan Build(FlowLineBuilder builder)
	{
		lock (_gate)
		{
			while (_packing > 0) Monitor.Wait(_gate);
			return builder.TraceLines(this);
		}
	}

	internal void PrepareField(int cells)
	{
		if (Speed?.Length == cells) return;
		Directions = new Vector3[cells];
		FirstPass = new Vector3[cells];
		Speed = new float[cells];
		Marks = new bool[cells];
		_windStrength = null;
	}

	internal void ReservePaths(int capacity)
	{
		if (_paths.Length < capacity) Array.Resize(ref _paths, capacity);
	}

	// 并行积分按种子序号独占一个槽。流线只读取本次写入的区间。
	internal FlowPoint[] Path(int seedIndex, int length)
	{
		ref var path = ref _paths[seedIndex];
		if (path?.Length != length) path = new FlowPoint[length];
		return path;
	}

	internal PrefetchedBatches<FlowMeshBuffer> Prefetch(FlowMeshPlan plan)
		=> new(plan.Count, PrefetchCount, (index, reusable, token) =>
		{
			lock (_gate)
			{
				// 取消时还没启动的旧页不能触碰已交给新请求的数组。
				token.ThrowIfCancellationRequested();
				_packing++;
			}
			try
			{
				// 前三页各取一个槽。此后由预取队列在消费结束后交回对应的缓冲区。
				if (reusable != null) return plan.PrepareBatch(index, reusable, token);
				return _pages[index] = plan.PrepareBatch(index, _pages[index], token);
			}
			finally
			{
				lock (_gate)
					if (--_packing == 0) Monitor.PulseAll(_gate);
			}
		});
}
