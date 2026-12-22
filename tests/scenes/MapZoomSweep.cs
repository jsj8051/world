using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using World.Render;
using static World.Render.MapZoomLevel;

namespace World.Tests;

/// <summary>在真实相机上验证切档顺序，并用同一取景下的渲染帧检查渐变和折返。</summary>
internal sealed class MapZoomSweep(WorldPresentation presentation, Camera3D camera, Func<Task<byte[]>> readFrame)
{
	readonly WorldView _view = presentation.GetNode<WorldView>("WorldView");
	Vector3 _direction;
	float _radius;
	double _duration;

	internal async Task CheckMode()
	{
		var mode = _view.Current;
		var facts = mode.Facts;
		_radius = facts.Ball.Radius;
		_duration = _view.ZoomTransitionSeconds;
		int coast = Enumerable.Range(0, facts.Ball.CellDirs.Length)
			.Where(i => !facts.FinalLand[i] && facts.Ball.CellNeighbors[i].Any(j => facts.FinalLand[j]))
			.MaxBy(i => Math.Abs(facts.OceanCurrentWarmth[i]) * facts.OceanCurrentStrength[i]);
		_direction = facts.Ball.CellDirs[coast];
		camera.Transform = new Transform3D(Basis.LookingAt(-_direction, Vector3.Up), _direction * _radius);
		var flows = _view.GetChildren().OfType<FlowParticleOverlay>().Where(node => node.Visible).ToArray();
		foreach (var flow in flows) flow.SetProcess(false);
		try
		{
			CheckThresholds();
			await CheckTransition(2.6f, 1.7f, Medium);
			await CheckTransition(1.7f, 1.12f, Near);
			if (!ReferenceEquals(mode, _view.Current))
				throw new InvalidOperationException($"{mode.Name} 缩放替换了地图快照");
		}
		finally
		{
			foreach (var flow in flows) flow.SetProcess(true);
		}
	}

	void Move(float ratio, double delta)
	{
		camera.Position = _direction * (ratio * _radius);
		presentation.Tick(delta);
	}

	void CheckThresholds()
	{
		Move(2.6f, _duration);
		var changes = new List<MapZoomLevel>();
		presentation.Zoom.Changed += changes.Add;
		try
		{
			// 每帧移动 0.01R，避开恰好落在阈值上的浮点舍入。阈值本身由控制器单测覆盖。
			for (int step = 260; step >= 110; step--)
			{
				float ratio = (step + 0.5f) / 100;
				CheckStep(ratio, ratio > 2.30f ? Far : ratio > 1.30f ? Medium : Near);
			}
			for (int step = 110; step <= 260; step++)
			{
				float ratio = (step + 0.5f) / 100;
				CheckStep(ratio, ratio < 1.35f ? Near : ratio < 2.40f ? Medium : Far);
			}
			// 在缓冲区内往返，随后直接跨越中景。
			foreach (float ratio in new[] { 2.41f, 2.31f, 2.39f, 2.29f, 2.39f, 2.31f, 1.7f,
				1.34f, 1.31f, 1.34f, 1.29f, 1.34f, 1.31f, 1.12f, 1.34f, 1.36f,
				1.31f, 1.34f, 1.7f, 2.39f, 2.31f, 2.41f, 2.31f, 2.39f, 2.6f })
				Move(ratio, 1.0 / 60);
			Move(1.12f, _duration);
			CheckLayers(Near);
			Move(2.6f, _duration);
			CheckLayers(Far);
		}
		finally { presentation.Zoom.Changed -= changes.Add; }
		if (!changes.SequenceEqual(new[] { Medium, Near, Medium, Far, Medium, Near, Medium, Far, Near, Far }))
			throw new InvalidOperationException($"{_view.Current.Name} 切档顺序错误 {string.Join(", ", changes)}");

		void CheckStep(float ratio, MapZoomLevel expected)
		{
			Move(ratio, 1.0 / 60);
			if (presentation.Zoom.Current != expected)
				throw new InvalidOperationException($"{_view.Current.Name} 在 {ratio}R 应处于 {expected}");
		}
	}

	void CheckLayers(MapZoomLevel level)
	{
		if (presentation.Zoom.Current != level)
			throw new InvalidOperationException($"{_view.Current.Name} 未到达 {level}");
		foreach (var layer in _view.GetChildren().OfType<IMapLayer>())
		{
			bool visible = layer switch
			{
				Node3D spatial => spatial.Visible,
				CanvasItem canvas => canvas.Visible,
				_ => throw new InvalidOperationException($"未知显示节点 {layer.Overlay}")
			};
			if (visible != _view.Current.Shows(layer.Overlay, level))
				throw new InvalidOperationException($"{_view.Current.Name} {level} 图层显隐错误 {layer.Overlay}");
		}
	}

	async Task CheckTransition(float from, float to, MapZoomLevel level)
	{
		// 固定取景和流线时间，只改变过渡进度。折返后再次以零时长回到同一机位取样。
		Move(to, 0);
		var start = await readFrame();
		var contour = _view.GetNode<ContourOverlay>("Contours");
		if (contour.Visible && level == Medium)
		{
			contour.Visible = false;
			long initialDifference = Difference(start, await readFrame());
			contour.Visible = true;
			GD.Print($"[ZOOM] {_view.Current.Name} initial vs hidden={initialDifference}");
			if (initialDifference != 0)
				throw new InvalidOperationException($"{_view.Current.Name} 主等值线在淡入开始前已显示");
		}
		Move(to, _duration / 2);
		long halfway = Difference(start, await readFrame());
		Move(from, _duration / 2);
		Move(to, 0);
		long reversed = Difference(start, await readFrame());
		Move(to, _duration);
		CheckLayers(level);
		long complete = Difference(start, await readFrame());
		GD.Print($"[ZOOM] {_view.Current.Name} {level} half={halfway} reversed={reversed} complete={complete}");
		if (!(0 < reversed && reversed < halfway && halfway < complete))
			throw new InvalidOperationException($"{_view.Current.Name} {level} 过渡未渐进或折返跳变");
	}

	static long Difference(byte[] start, byte[] sample)
	{
		long total = 0;
		for (int i = 0; i < start.Length; i++) total += Math.Abs(start[i] - sample[i]);
		return total;
	}
}
