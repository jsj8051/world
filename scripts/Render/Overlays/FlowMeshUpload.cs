using System;
using System.Runtime.CompilerServices;
using Godot;
using World.Utils;

namespace World.Render;

/// <summary>一个可整体缓存的流场。模板、实例和采样纹理拥有相同的生命周期。</summary>
internal sealed class FlowMeshResources : IDisposable
{
	internal FloatTexturePages Samples { get; private set; }
	internal readonly MultiMesh Lines = new();
	readonly ArrayMesh _strip = new();

	internal void AllocateSamples(FlowMeshPlan plan)
		=> Samples = new FloatTexturePages(plan.Width, plan.Height, plan.Count);

	internal void BuildInstances(FlowMeshPlan layout)
	{
		var bounds = new Aabb(-Vector3.One * layout.Radius, Vector3.One * (2 * layout.Radius));
		var vertices = new Vector3[layout.MaxPoints * 2];
		for (int i = 0; i < layout.MaxPoints; i++)
		{
			vertices[2 * i] = new Vector3(i, -1f, 0);
			vertices[2 * i + 1] = new Vector3(i, 1f, 0);
		}
		MeshSurfaceUpload.Add(_strip, Mesh.PrimitiveType.TriangleStrip, vertices);
		_strip.CustomAabb = bounds;
		Lines.Mesh = _strip;
		Lines.CustomAabb = bounds;
		Lines.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
		Lines.UseCustomData = true;
		Lines.InstanceCount = layout.Instances.Length / FlowMeshPlan.InstanceFloats;
		Lines.SetBuffer(layout.Instances);
	}

	public void Dispose()
	{
		Lines.Dispose();
		_strip.Dispose();
		Samples?.Dispose();
	}
}

/// <summary>场景线程按序提交纹理页，全部就绪后再创建实例并移交给图层。</summary>
internal sealed class FlowMeshUpload(FlowMeshPlan plan, FlowWorkspace workspace) : IDisposable
{
	FlowMeshResources _resources = new();
	readonly PrefetchedBatches<FlowMeshBuffer> _work = workspace.Prefetch(plan);
	double _lastMs;

	internal static void PrepareBindings()
	{
		DeviceTexture.PrepareBindings();
		RuntimeHelpers.RunClassConstructor(typeof(MultiMesh).TypeHandle);
	}

	internal bool TryFinish(TimeBudget budget, out FlowMeshResources result)
	{
		result = null;
		if (budget.Expired) return false;
		if (_resources.Samples == null)
		{
			// 分配整张纹理数组时可能需要等待驱动。预取已经启动，让分配独占这一轮。
			_resources.AllocateSamples(plan);
			return false;
		}
		if (_resources.Samples.Texture == null)
		{
			while (!_work.Complete)
			{
				if (!budget.CanStart(_lastMs)) return false;
				double start = budget.ElapsedMs;
				if (!_work.TryConsume(AddPage)) return false;
				_lastMs = budget.ElapsedMs - start;
			}
			if (!budget.CanStart(_lastMs)) return false;
			_resources.Samples.Finish();
			// 首次创建实例和绑定材质不能中断，单独留一轮预算。
			return false;
		}
		_resources.BuildInstances(plan);
		result = _resources;
		_resources = null;
		return true;
	}

	void AddPage(FlowMeshBuffer buffer) => _resources.Samples.Append(buffer.Pixels);

	public void Dispose()
	{
		_work.Dispose();
		_resources?.Dispose();
		_resources = null;
	}
}
