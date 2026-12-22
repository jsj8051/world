using System;
using System.Threading;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>风和洋流共用的场景端。只负责调度、上传、按地图缓存网格和更新着色器。</summary>
internal abstract partial class FlowParticleOverlay : MultiMeshInstance3D, IMapZoomBlendLayer, IMapLayerOpacity, IMapLayerOrder, IPreparedMapLayer
{
	protected const float TailScaleReference = 0.7f;     // 近景尾长压缩参考缩放
	protected const float TailScaleMax = 30f;

	ShaderMaterial _material;
	FlowLayerRule _rule;
	MapZoomBlend _zoom = MapZoomBlend.At(MapZoomLevel.Medium);
	public abstract MapOverlay Overlay { get; }
	public void SetContext(WorldFacts facts, MapMode mode, bool enabled)
	{
		_rule = mode.Layers.RuleFor(Overlay) as FlowLayerRule;
		SetFlow(facts, mode, enabled);
	}

	protected abstract void SetFlow(WorldFacts facts, MapMode mode, bool enabled);

	public void SetZoomBlend(MapZoomBlend blend)
	{
		_zoom = blend;
		_material?.SetShaderParameter("u_density", _rule?.Density.Sample(blend) ?? 1f);
		_material?.SetShaderParameter("u_min_arc", _rule?.MinimumArcRadians.Sample(blend) ?? 0f);
	}

	int _drawOrder;
	float _opacity = 1f;
	public void SetOpacity(float opacity)
	{
		_opacity = opacity;
		_material?.SetShaderParameter("u_layer_opacity", opacity);
	}
	public void SetDrawOrder(int order)
	{
		_drawOrder = order;
		if (_material != null) _material.RenderPriority = order;
	}

	Vector2 _lastViewport;
	float _lastTailScale = -1f;
	float _flowTime;
	float _rateScale = 1f;
	float _radius;
	readonly LatestTask<FlowMeshPlan> _work = new();
	readonly LatestTask<ShaderMaterial> _materialLoad = new(static material => material?.Dispose());
	readonly ResourceCache<(int Month, int Kind), FlowMeshResources> _cache;
	readonly FlowWorkspaceCache _workspaces;
	FlowWorkspace _workspace;
	FlowMeshUpload _upload;
	FlowMeshResources _active;
	long _payloadBytes;
	WorldFacts _facts;
	(int Month, int Kind) _key;

	protected FlowParticleOverlay(FlowWorkspaceCache workspaces, int cacheSlots, int cacheMiB)
	{
		_workspaces = workspaces;
		_cache = new(cacheSlots, cacheMiB * 1024L * 1024L);
	}

	protected abstract string MaterialPath { get; }

	protected void HideFlow(WorldFacts facts)
	{
		CancelUpload();
		Visible = false;
		if (_active != null)
		{
			Multimesh = null;
			_material.SetShaderParameter("u_flow_points", default);
			_cache.Store(_key, _active, _payloadBytes);
			_active = null;
		}
		if (!ReferenceEquals(facts, _facts))
		{
			_cache.Clear();
			_workspaces.Clear();
			_facts = facts;
		}
	}

	protected void RequestFlow(WorldFacts facts, (int Month, int Kind) key, Func<CancellationToken, FlowLineBuilder> createBuilder)
	{
		if (ReferenceEquals(facts, _facts) && _key == key && (_active != null || _work.Pending || _upload != null)) return;
		HideFlow(facts);
		_key = key;
		_radius = facts.Ball.Radius;
		CastShadow = ShadowCastingSetting.Off;
		if (_cache.TryTake(key, out var cached, out _payloadBytes))
		{
			ShowMesh(cached);
			return;
		}
		if (_material == null)
		{
			string path = MaterialPath;
			_materialLoad.Start(token => LoadMaterial(path, token));
		}
		var workspace = _workspaces.Take();
		_workspace = workspace;
		_work.Start(token => workspace.Build(createBuilder(token)));
	}

	static ShaderMaterial LoadMaterial(string path, CancellationToken token)
	{
		FlowMeshUpload.PrepareBindings();
		token.ThrowIfCancellationRequested();
		// 每个图层独占材质。仅共享只读的着色器，避免多个查看器相互覆盖动画时间和采样页。
		return ResourceLoader.Load<ShaderMaterial>(path, cacheMode: ResourceLoader.CacheMode.Ignore);
	}

	bool IPreparedMapLayer.FinishPreparation(TimeBudget budget)
	{
		try
		{
			if (_work.Pending) return PrepareUpload(budget);
			if (_upload == null) return true;
			if (!_upload.TryFinish(budget, out var mesh)) return false;
			FinishUpload();
			ShowMesh(mesh);
			return true;
		}
		catch
		{
			CancelUpload();
			throw;
		}
	}

	bool PrepareUpload(TimeBudget budget)
	{
		if (budget.Expired) return false;
		if (_material == null)
		{
			if (!_materialLoad.TryTake(out var material)) return false;
			if (material?.Shader == null)
			{
				material?.Dispose();
				throw new InvalidOperationException($"流场材质不可用 {MaterialPath}");
			}
			_material = material;
			return false;
		}
		if (!_work.TryTake(out var plan)) return false;
		if (plan == null || plan.Count == 0)
		{
			FinishUpload();
			return true;
		}
		_payloadBytes = plan.PayloadBytes;
		_cache.MakeRoom(_payloadBytes);
		_upload = new FlowMeshUpload(plan, _workspace);
		return false;
	}

	void ShowMesh(FlowMeshResources mesh)
	{
		_active = mesh;
		using Variant samples = mesh.Samples.Texture;
		_material.SetShaderParameter("u_flow_points", samples);
		SetZoomBlend(_zoom);
		_material.SetShaderParameter("u_layer_opacity", _opacity);
		_material.RenderPriority = _drawOrder;
		MaterialOverride = _material;
		Multimesh = mesh.Lines;
		Visible = true;
	}

	void IPreparedMapLayer.CancelPreparation() => CancelUpload();

	void CancelUpload()
	{
		_materialLoad.Cancel();
		_work.Cancel();
		FinishUpload();
	}

	void FinishUpload()
	{
		_upload?.Dispose();
		_upload = null;
		if (_workspace == null) return;
		_workspaces.Return(_workspace);
		_workspace = null;
	}

	public void ReleaseResources()
	{
		CancelUpload();
		if (_active != null)
		{
			Multimesh = null;
			_material.SetShaderParameter("u_flow_points", default);
			_active.Dispose();
			_active = null;
		}
		_cache.Dispose();
		_workspaces.Clear();
		_facts = null;
		if (_material != null)
		{
			MaterialOverride = null;
			_material.Dispose();
			_material = null;
		}
		_lastViewport = default;
		_lastTailScale = -1f;
	}
	public override void _ExitTree() => ReleaseResources();

	public void UpdateCamera(Camera3D camera)
	{
		if (_active == null || _material == null || camera == null || _radius <= 0f) return;

		var viewport = camera.GetViewport();
		if (viewport != null)
		{
			var size = viewport.GetVisibleRect().Size;
			if (size != _lastViewport && size.X > 0f && size.Y > 0f)
			{
				_lastViewport = size;
				_material.SetShaderParameter("u_viewport", size);
			}
		}

		float zoom = Mathf.Clamp(camera.GlobalPosition.DistanceTo(GlobalTransform.Origin) / _radius, 1.02f, 8f);
		float tailScale = Mathf.Clamp(TailScaleReference / Mathf.Max(zoom - 1f, 0.02f), 1f, TailScaleMax);
		if (Math.Abs(tailScale - _lastTailScale) > 0.01f)
		{
			_lastTailScale = tailScale;
			_material.SetShaderParameter("u_tail_scale", tailScale);
		}
		// 屏幕速度 = 世界速度 × px/rad × rateScale；px/rad ∝ 1/(zoom−1)，所以 rateScale 同步反比
		// 才能让贴近地表的箭头不飞成一片。时间在 _Process 里积分，rateScale 变化不跳相位。
		_rateScale = Mathf.Clamp((zoom - 1f) / 0.7f, 0.03f, 1f);
	}

	public override void _Process(double delta)
	{
		if (!Visible || _material == null) return;
		_flowTime += (float)delta * _rateScale;
		_material.SetShaderParameter("u_time", _flowTime);
	}
}
