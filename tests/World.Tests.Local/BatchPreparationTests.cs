using System;
using System.Threading;
using World.Utils;

namespace World.Tests;

internal static class BatchPreparationTests
{
	static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

	internal static void OrderedReuse()
	{
		using var firstGate = new ManualResetEventSlim();
		using var secondReady = new ManualResetEventSlim();
		int created = 0, consumed = 0;
		using var batches = new PrefetchedBatches<int[]>(9, 2, (index, buffer, token) =>
		{
			if (index == 0 && !firstGate.Wait(Timeout, token)) throw new TimeoutException();
			if (buffer == null)
			{
				Interlocked.Increment(ref created);
				buffer = new int[1];
			}
			else Program.True(buffer[0] == -1, "前一次消费结束前就覆盖了缓冲区");
			buffer[0] = index;
			if (index == 1) secondReady.Set();
			return buffer;
		});
		Program.True(secondReady.Wait(Timeout) && !batches.TryConsume(_ => throw new Exception("提前交付")),
			"第二批先完成时应等待第一批");
		firstGate.Set();
		Program.True(SpinWait.SpinUntil(() =>
		{
			while (batches.TryConsume(buffer =>
			{
				Program.True(buffer[0] == consumed++, "预取结果丢失、重复或乱序");
				buffer[0] = -1;
			})) { }
			return batches.Complete;
		}, Timeout) && consumed == 9 && created == 2, "批次未完成或未复用工作区");
	}

	internal static void CancelAndFail()
	{
		using var started = new ManualResetEventSlim();
		using var retired = new ManualResetEventSlim();
		using var batches = new PrefetchedBatches<int[]>(4, 1, (_, _, token) =>
		{
			started.Set();
			if (token.WaitHandle.WaitOne(Timeout)) retired.Set();
			return new int[1];
		});
		Program.True(started.Wait(Timeout), "批次未启动");
		batches.Dispose();
		Program.True(retired.Wait(Timeout) && !batches.TryConsume(_ => { }), "取消后仍在等待或交付过期批次");

		using var failed = new PrefetchedBatches<int[]>(1, 1, (_, _, _) => throw new InvalidOperationException("batch"));
		bool observed = false;
		try { SpinWait.SpinUntil(() => failed.TryConsume(_ => { }), Timeout); }
		catch (InvalidOperationException error) when (error.Message == "batch") { observed = true; }
		Program.True(observed, "后台准备失败应向消费者报告原始错误");
	}
}
