using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Godot;
using World.H3Grid;
using World.Utils.H3;

namespace World.Render;

internal sealed record CellMeshChunk(ulong Parent, Vector3 Direction, CellMeshGeometry High, CellMeshGeometry Low);

/// <summary>按基格顺序生产专题图网格。队列满时暂停生产，避免堆积整颗球的临时数组。</summary>
internal sealed class CellMeshStream : IDisposable
{
	const int BatchSize = 8;
	readonly Channel<CellMeshChunk> _chunks = Channel.CreateBounded<CellMeshChunk>(BatchSize);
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
		var options = new ParallelOptions
		{
			CancellationToken = token,
			MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount - 1, 1, BatchSize)
		};
		for (int start = 0; start < parents.Length; start += BatchSize)
		{
			var batch = new CellMeshChunk[Math.Min(BatchSize, parents.Length - start)];
			Parallel.For(0, batch.Length, options, offset =>
			{
				ulong parent = parents[start + offset];
				var high = CellMeshGeometry.Build(ball, parent, ball.Res, width, height, token);
				var low = ball.Res == 0 ? null : CellMeshGeometry.Build(ball, parent, ball.Res - 1, width, height, token);
				batch[offset] = new CellMeshChunk(parent, CellQuery.CellDir(parent), high, low);
			});
			foreach (var chunk in batch) await _chunks.Writer.WriteAsync(chunk, token).ConfigureAwait(false);
		}
	}

	internal bool TryRead(out CellMeshChunk chunk)
	{
		if (_chunks.Reader.TryRead(out chunk)) return true;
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
