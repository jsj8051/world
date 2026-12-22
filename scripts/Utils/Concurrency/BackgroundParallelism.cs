using System;
using System.Threading;
using System.Threading.Tasks;

namespace World.Utils;

/// <summary>为并行计算共享线程池上的并发额度。只调度独立计算，外层任务及其等待不占用额度。</summary>
internal static class BackgroundParallelism
{
	const int MaxConcurrency = 8;
	static readonly int Capacity = Math.Clamp(Environment.ProcessorCount - 1, 1, MaxConcurrency);
	static readonly TaskScheduler Scheduler =
		new ConcurrentExclusiveSchedulerPair(TaskScheduler.Default, Capacity).ConcurrentScheduler;

	internal static ParallelOptions Options(CancellationToken cancellation, int maxWorkers = MaxConcurrency)
		=> new()
		{
			CancellationToken = cancellation,
			TaskScheduler = Scheduler,
			MaxDegreeOfParallelism = Math.Min(Capacity, maxWorkers),
		};

	/// <summary>按互不重叠的半开区间分配工作。小批量直接执行，避免排队和逐项调度。</summary>
	internal static void ForRanges(int count, int blockSize, CancellationToken cancellation, Action<int, int> process)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(count);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockSize);
		ArgumentNullException.ThrowIfNull(process);
		cancellation.ThrowIfCancellationRequested();
		if (count == 0) return;
		if (count <= blockSize)
		{
			process(0, count);
			return;
		}
		Parallel.For(0, 1 + (count - 1) / blockSize, Options(cancellation), block =>
		{
			int start = block * blockSize;
			process(start, start + Math.Min(blockSize, count - start));
		});
	}

	/// <summary>分块执行相互独立的逐项计算，避免为每个索引单独调度。</summary>
	internal static void ForEachIndex(int count, Action<int> process)
		=> ForRanges(count, 4096, default, (start, end) =>
		{
			for (int i = start; i < end; i++) process(i);
		});
}
