using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>风和洋流共用的场景端。只负责调度、上传、按地图缓存网格和更新着色器。</summary>
internal abstract partial class FlowParticleOverlay : MeshInstance3D, IPreparedMapLayer
{
	protected const float TailScaleReference = 0.7f;     // 近景尾长压缩参考缩放
	protected const float TailScaleMax = 30f;
	protected const float DepthBias = 6.0e-5f;           // NDC 深度偏移：比河流的 1e-4 小，让河线压在最上层
	protected const int CometLutWidth = 512;
	protected const int CometLutVariants = 4;
	protected const string ShaderPath = "res://shaders/flow_particles.gdshader";

	ShaderMaterial _material;
	Vector2 _lastViewport;
	float _lastTailScale = -1f;
	float _flowTime;
	float _rateScale = 1f;
	float _radius;
	readonly LatestTask<RibbonMeshData> _work = new();
	readonly Dictionary<(int, int), ArrayMesh> _cache = new();
	readonly Queue<(int, int)> _cacheOrder = new();
	WorldFacts _facts;
	(int, int) _key;
	const int CacheLimit = 6;

	protected abstract float CycleU { get; }
	protected abstract float CometRate { get; }
	protected abstract string LogTag { get; }

	/// <summary>LUT 每行的占空比 = 基值 + 行号 × 步进（各层头尾比例不同）。</summary>
	protected abstract float LutDutyBase { get; }
	protected abstract float LutDutyStep { get; }
	protected abstract float LutPowerBase { get; }
	protected abstract float LutPowerStep { get; }
	protected abstract float LutTailAmplitude { get; }

	protected virtual void ConfigureMaterial(ShaderMaterial material) { }

	protected void HideFlow()
	{
		_work.Cancel();
		Visible = false;
	}

	protected void RequestFlow(WorldFacts facts, (int, int) key, Func<CancellationToken, RibbonMeshData> build)
	{
		if (!ReferenceEquals(facts, _facts))
		{
			_cache.Clear();
			_cacheOrder.Clear();
			_facts = facts;
		}
		else if (_work.Pending && _key == key) return;
		HideFlow();
		_key = key;
		_radius = facts.Ball.Radius;
		CastShadow = ShadowCastingSetting.Off;
		if (_cache.TryGetValue(key, out var cached)) ShowMesh(cached);
		else _work.Start(build);
	}

	public bool FinishPreparation()
	{
		if (!_work.Pending) return true;
		if (!_work.TryTake(out var data)) return false;
		if (data == null || data.Positions.Length == 0) return true;
		var mesh = new ArrayMesh();
		data.UploadTo(mesh);
		if (_cache.Count >= CacheLimit) _cache.Remove(_cacheOrder.Dequeue());
		_cache.Add(_key, mesh);
		_cacheOrder.Enqueue(_key);
		ShowMesh(mesh);
		return true;
	}

	void ShowMesh(ArrayMesh mesh)
	{
		if (!EnsureMaterial()) return;
		Mesh = mesh;
		MaterialOverride = _material;
		Visible = true;
	}

	public void StopPreparing() => _work.Cancel();
	public override void _ExitTree() => StopPreparing();

	public void UpdateCamera(Camera3D camera)
	{
		if (_material == null || camera == null || _radius <= 0f) return;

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
		// 才能让贴近地表的彗星不飞成一片。时间在 _Process 里积分，rateScale 变化不跳相位。
		_rateScale = Mathf.Clamp((zoom - 1f) / 0.7f, 0.03f, 1f);
	}

	public override void _Process(double delta)
	{
		if (!Visible || _material == null) return;
		_flowTime += (float)delta * _rateScale;
		_material.SetShaderParameter("u_time", _flowTime);
	}

	// 5. 材质 / 彗星 LUT
	protected bool EnsureMaterial()
	{
		if (_material != null) return true;
		if (!ShaderMaterialFactory.TryCreate(ShaderPath, LogTag, out _material)) return false;

		_material.SetShaderParameter("u_viewport", new Vector2(1920f, 1080f));
		_material.SetShaderParameter("u_cycle", CycleU);
		_material.SetShaderParameter("u_rate", CometRate);
		_material.SetShaderParameter("u_tail_scale", 1.0f);
		_material.SetShaderParameter("u_time", 0.0f);
		_material.SetShaderParameter("u_depth_bias", DepthBias);
		_material.SetShaderParameter("u_comet_tex", BuildCometTexture());
		ConfigureMaterial(_material);
		return true;
	}

	/// <summary>512×4 的剖面 LUT：p=0 是亮头，随后衰减成尾，duty 之后是暗间隙。</summary>
	ImageTexture BuildCometTexture()
	{
		int w = CometLutWidth, h = CometLutVariants;
		var bytes = new byte[w * h];

		for (int row = 0; row < h; row++)
		{
			float duty = LutDutyBase + LutDutyStep * row;
			float power = LutPowerBase + LutPowerStep * row;

			for (int x = 0; x < w; x++)
			{
				float p = x / (float)w;
				float value = 0f;
				if (p < duty)
				{
					float t = p / duty;
					float head = Mathf.Exp(-t * t * 120f);
					float tail = Mathf.Pow(1f - t, power) * LutTailAmplitude;
					float grain = 0.86f + 0.14f * Mathf.Sin(t * 33f + row * 1.9f);
					value = Mathf.Max(head, tail * grain);
				}
				bytes[row * w + x] = (byte)Math.Round(Mathf.Clamp(value, 0f, 1f) * 255f);
			}
		}

		using var image = Image.CreateFromData(w, h, false, Image.Format.R8, bytes);
		return ImageTexture.CreateFromImage(image);
	}

}
