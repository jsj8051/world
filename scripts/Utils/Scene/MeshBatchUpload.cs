using System;
using Godot;

namespace World.Utils;

/// <summary>场景线程按剩余预算提交独占的网格批次。全部完成后移交所有权，中途取消会释放半成品。</summary>
internal class MeshBatchUpload<T>(IBatchSource<T> batches, Action<ArrayMesh, T> upload) : IDisposable where T : class
{
	ArrayMesh _mesh = new();
	double _lastUploadMs;

	internal MeshBatchUpload(T[] batches, Action<ArrayMesh, T> upload) : this(new ReadyBatches<T>(batches), upload) { }

	void UploadBatch(T batch) => upload(_mesh, batch);

	internal bool TryFinish(TimeBudget budget, out ArrayMesh mesh)
	{
		mesh = null;
		while (!batches.Complete)
		{
			if (!budget.CanStart(_lastUploadMs)) return false;
			double start = budget.ElapsedMs;
			if (!batches.TryConsume(UploadBatch)) return false;
			_lastUploadMs = budget.ElapsedMs - start;
		}
		// 最后一批之后仍要绑定材质与纹理，留足时间再移交网格。
		if (!budget.CanStart(_lastUploadMs)) return false;
		batches.Dispose();
		mesh = _mesh;
		_mesh = null;
		return true;
	}

	public void Dispose()
	{
		batches.Dispose();
		_mesh?.Dispose();
		_mesh = null;
	}
}
