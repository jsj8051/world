using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using World.H3Grid;
using World.Utils.H3;
using World.Utils;

namespace World.Render;

internal sealed record CellMeshChunk(ulong Parent, CellMeshGeometry High, CellMeshGeometry Low);

/// <summary>按基格顺序生产专题图网格。队列满时暂停生产，避免堆积整颗球的临时数组。</summary>
internal sealed class CellMeshStream : IDisposable
{
	const int BatchSize = 8;
	readonly Channel<CellMeshChunk> _chunks = Channel.CreateBounded<CellMeshChunk>(BatchSize);
	// 同一球壳内，两档网格的数组长度只取决于基格是否为五边形。
	readonly ConcurrentQueue<CellMeshChunk> _hexagons = new();
	readonly ConcurrentQueue<CellMeshChunk> _pentagons = new();
	readonly CancellationTokenSource _stop = new();
	readonly Task _producer;
	internal int Count { get; }

	internal CellMeshStream(Ball ball)
	{
		ulong[] parents = H3.GetRes0Cells();
		Count = parents.Length;
		var token = _stop.Token;
		_producer = Task.Run(() => Produce(ball, parents, token));
	}

	async Task Produce(Ball ball, ulong[] parents, CancellationToken token)
	{
		var (width, height) = MapTextureData.CellSize(ball.CellIds.Length);
		var options = BackgroundParallelism.Options(token, BatchSize);
		for (int start = 0; start < parents.Length; start += BatchSize)
		{
			var batch = new CellMeshChunk[Math.Min(BatchSize, parents.Length - start)];
			Parallel.For(0, batch.Length, options, offset =>
			{
				ulong parent = parents[start + offset];
				AvailableBuffers(parent).TryDequeue(out var reusable);
				var high = CellMeshGeometry.Build(ball, parent, ball.Res, width, height, token, reusable?.High);
				var low = ball.Res == 0 ? null :
					CellMeshGeometry.Build(ball, parent, ball.Res - 1, width, height, token, reusable?.Low);
				batch[offset] = new CellMeshChunk(parent, high, low);
			});
			foreach (var chunk in batch) await _chunks.Writer.WriteAsync(chunk, token).ConfigureAwait(false);
		}
	}

	ConcurrentQueue<CellMeshChunk> AvailableBuffers(ulong parent)
		=> H3.IsPentagon(parent) ? _pentagons : _hexagons;

	/// <summary>仅在同步回调内借用数组。回调结束后生产线程可以覆盖它们。</summary>
	internal bool TryConsume(Action<CellMeshChunk> consume)
	{
		if (_chunks.Reader.TryRead(out var chunk))
		{
			consume(chunk);
			AvailableBuffers(chunk.Parent).Enqueue(chunk);
			return true;
		}
		if (_producer.IsFaulted) _producer.GetAwaiter().GetResult();
		return false;
	}

	public void Dispose()
	{
		_stop.Cancel();
		_ = _producer.ContinueWith(task =>
		{
			_ = task.Exception;
			_stop.Dispose();
		}, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
	}
}
