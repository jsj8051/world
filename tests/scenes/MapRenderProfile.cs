using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using World.Application.Loading;
using World.Data;
using World.Render;
using World.UI.Components;
using Info = Godot.RenderingServer.RenderingInfo;

namespace World.Tests;

/// <summary>使用真实渲染设备和固定的独立视口测量地图，不依赖窗口尺寸或页面布局。</summary>
public partial class MapRenderProfile : Node
{
	const int Samples = 90;
	SubViewport _viewport;
	WorldPresentation _presentation;

	public override async void _Ready()
	{
		try
		{
			var args = OS.GetCmdlineUserArgs();
			bool flowStartup = args.Contains("--flow-startup");
			_viewport = new SubViewport
			{
				Size = new Vector2I(2560, 1440),
				OwnWorld3D = true,
				Msaa3D = GetViewport().Msaa3D,
				RenderTargetUpdateMode = SubViewport.UpdateMode.Always
			};
			AddChild(_viewport);
			// 读取设备信息本身会初始化 Godot 的绑定。首开测量必须推迟到流场就绪后再读。
			if (!flowStartup) EnableGpuTiming();
			var world = await Task.Run(() => new WorldGenerationJob().Run(new WorldSpec { Seed = 42 },
				new WorldGenerationOptions(4), default));
			_presentation = GD.Load<PackedScene>("res://scenes/render/WorldPresentation.tscn").Instantiate<WorldPresentation>();
			_viewport.AddChild(_presentation);
			_presentation.SetInteractionEnabled(false);
			for (int i = 0; i < 30; i++) await NextFrame();
			if (!flowStartup) GD.Print($"[GPU] empty {MemoryReport()}");
			var modes = WorldGenMapModes.CreateAll(world.Source);
			int mapCount = modes.Count;
			if (!args.Contains("--dock-preview")) modes.Add(new MonthlyRiverMode(world.Source));
			_presentation.InitializeIncremental(world.Source, modes, WorldMapLayers.CreateNatural());
			await WaitFor(() => _presentation.StepBuild(8));
			var ball = _presentation.GetNode<WorldView>("WorldView").GetChildren().OfType<BallView>().Single();
			await WaitFor(() => ball.UploadedChunks == 122);
			if (args.Contains("--dock-preview"))
			{
				await CaptureDock();
				_presentation.Free();
				GetTree().Quit();
				return;
			}
			if (args.Contains("--zoom-check"))
			{
				var sweep = new MapZoomSweep(_presentation, _viewport.GetCamera3D(), ReadFrame);
				for (int i = 0; i < mapCount; i++)
				{
					_presentation.Modes.SelectMode(i);
					await WaitFor(() => _presentation.DisplayedMode.Current.Layers == modes[i].Layers && _presentation.StepBuild(0));
					await sweep.CheckMode();
				}
				GD.Print($"[ZOOM] passed {mapCount} modes");
				_presentation.Free();
				GetTree().Quit();
				return;
			}
			if (args.Contains("--current-preview") || args.Contains("--wind-preview") || args.Contains("--terrain-preview") || args.Contains("--elevation-preview") ||
				args.Contains("--precipitation-preview") || args.Contains("--temperature-preview"))
			{
				if (args.Contains("--terrain-preview")) await CaptureZoomViews("terrain", CheckTerrainSettings);
				if (args.Contains("--elevation-preview"))
				{
					await SelectMode<ElevationMode>();
					await CaptureZoomViews("elevation", CheckContourSettings);
				}
				if (args.Contains("--precipitation-preview"))
					await CaptureClimateViews<PrecipitationMode>("precipitation");
				if (args.Contains("--temperature-preview"))
					await CaptureClimateViews<TemperatureMode>("temperature");
				if (args.Contains("--current-preview"))
				{
					await SelectMode<OceanCurrentMode>();
					await CaptureZoomViews("current", CheckFlowSettings);
				}
				if (args.Contains("--wind-preview"))
				{
					_presentation.Modes.SelectMode<WindMode>();
					await WaitFor(() => _presentation.DisplayedMode.Current is WindMode && _presentation.StepBuild(0));
					await CaptureZoomViews("wind", CheckFlowSettings);
					_presentation.Modes.SelectParameter(7);
					_presentation.Modes.SelectVariant(1);
					await WaitFor(() => _presentation.DisplayedMode.Current is WindMode { SelectedMonth: 7, VariantIndex: 1 }
						&& _presentation.StepBuild(0));
					await CaptureZoomViews("wind-july-low", CheckFlowSettings);
				}
				_presentation.Free();
				GetTree().Quit();
				return;
			}
			if (!flowStartup)
			{
				await Measure("terrain");
				await SelectMode<TemperatureMode>();
				await Measure("temperature");
				await SelectMode<MonthlyRiverMode>();
				await CheckOcclusion(ball);
			}
			await SelectMode<WindMode>();
			if (flowStartup) EnableGpuTiming();
			await Measure("wind");
			await CheckFlowFrames("WindFlow");
			await SelectMode<OceanCurrentMode>();
			await Measure("current");
			await CheckFlowFrames("CurrentFlow");
			await CheckWindCache();
			if (!flowStartup) await CheckRiverStyles();
			_presentation.Free();
			for (int i = 0; i < 30; i++) await NextFrame();
			GD.Print($"[GPU] closed {MemoryReport()}");
			GetTree().Quit();
		}
		catch (Exception error)
		{
			GD.PushError($"[GPU] {error}");
			GetTree().Quit(1);
		}
	}

	async Task CaptureDock()
	{
		var panels = new CanvasLayer();
		_viewport.AddChild(panels);
		var dock = GD.Load<PackedScene>("res://scenes/components/MapDock.tscn").Instantiate<MapDock>();
		panels.AddChild(dock);
		using var binding = new MapDockPresenter(dock, _presentation.Modes, _presentation.Zoom, _presentation.Rendering);
		await Capture("collapsed");
		dock.GetNode<Button>("%Pin").ButtonPressed = true;
		await ToSignal(GetTree().CreateTimer(0.3), SceneTreeTimer.SignalName.Timeout);
		await Capture("terrain");
		await SelectMode<ElevationMode>();
		await Capture("elevation");
		await SelectMode<PrecipitationMode>();
		await Capture("rain");
		_presentation.Modes.SelectParameter(7);
		await WaitFor(() => _presentation.DisplayedMode.Current.SelectedMonth == 7);
		await Capture("july");
		await SelectMode<TemperatureMode>();
		await Capture("temperature");
		var camera = _viewport.GetCamera3D();
		var original = camera.Transform;
		foreach (var (name, ratio) in new[] { ("temperature-far", 2.6f), ("temperature-near", 1.12f) })
		{
			camera.Position = original.Origin.Normalized() * (ratio * _presentation.DisplayedMode.Current.Facts.Ball.Radius);
			_presentation.Tick(1);
			await Capture(name);
		}
		camera.Transform = original;
		_presentation.Tick(1);
		await SelectMode<WindMode>();
		await Capture("wind");
		await SelectMode<OceanCurrentMode>();
		await Capture("current");

		async Task Capture(string name)
		{
			for (int i = 0; i < 5; i++) await NextFrame();
			using var frame = _viewport.GetTexture().GetImage();
			using var panel = frame.GetRegion(new Rect2I(780, 1140, 1000, 300));
			string path = $"res://logs/map-dock-{name}.png";
			if (panel.SavePng(path) != Error.Ok) throw new InvalidOperationException(path);
			GD.Print($"[GPU] {path} {dock.GetGlobalRect()}");
		}
	}

	void EnableGpuTiming()
	{
		if (RenderingServer.GetRenderingDevice() == null)
			throw new InvalidOperationException("需要实际渲染设备，请去掉 --headless 并使用 Forward+。");
		RenderingServer.ViewportSetMeasureRenderTime(_viewport.GetViewportRid(), true);
		GD.Print($"[GPU] {RenderingServer.GetVideoAdapterName()} {RenderingServer.GetCurrentRenderingDriverName()} " +
			$"{RenderingServer.GetCurrentRenderingMethod()} {_viewport.Size} MSAA={_viewport.Msaa3D}");
	}

	async Task CheckWindCache()
	{
		var wind = _presentation.GetNode<MultiMeshInstance3D>("WorldView/WindFlow");
		await SelectMode<WindMode>();
		var june = wind.Multimesh;
		var juneTexture = Samples();
		for (int month = 7; month <= 9; month++)
		{
			_presentation.Modes.SelectParameter(month);
			await WaitFor(() => _presentation.DisplayedMode.Current.SelectedMonth == month && _presentation.StepBuild(0),
				$"WindMode/{month}");
			if (!wind.Visible || wind.Multimesh == june || Samples() == juneTexture ||
				GodotObject.IsInstanceValid(june) != (month < 9) || GodotObject.IsInstanceValid(juneTexture) != (month < 9))
				throw new InvalidOperationException("风场实例与纹理未同步切换或淘汰。");
		}
		GD.Print($"[GPU] wind cache eviction passed {MemoryReport()}");

		TextureLayered Samples()
		{
			using var texture = ((ShaderMaterial)wind.MaterialOverride).GetShaderParameter("u_flow_points");
			return texture.As<TextureLayered>();
		}
	}

	async Task CheckFlowFrames(string name)
	{
		var layer = _presentation.GetNode<GeometryInstance3D>($"WorldView/{name}");
		var material = (ShaderMaterial)layer.MaterialOverride;
		layer.SetProcess(false);
		var camera = _viewport.GetCamera3D();
		var original = camera.Transform;
		try
		{
			foreach (var view in new[] { "default", "near" })
			{
				if (view == "near") camera.Position = original.Origin.Normalized() * (_presentation.DisplayedMode.Current.Facts.Ball.Radius * 1.15f);
				_presentation.Tick(1);
				layer.Visible = false;
				var empty = await ReadFrame();
				layer.Visible = true;
				material.SetShaderParameter("u_time", 0.375f);
				var first = await ReadFrame();
				{
					using var density = material.GetShaderParameter("u_density");
					material.SetShaderParameter("u_density", density.AsSingle() * 0.25f);
					var sparse = await ReadFrame();
					material.SetShaderParameter("u_density", density);
					if (sparse.AsSpan().SequenceEqual(first) || sparse.AsSpan().SequenceEqual(empty))
						throw new InvalidOperationException($"{name} {view} 降低密度后流线未变化或全部消失");
				}
				material.SetShaderParameter("u_time", 0.625f);
				var second = await ReadFrame();
				if (empty.AsSpan().SequenceEqual(first) || first.AsSpan().SequenceEqual(second))
					throw new InvalidOperationException($"{name} {view} 流线不可见或未随时间移动");
				GD.Print($"[GPU] {name} {view} visible and animated");
			}
		}
		finally
		{
			camera.Transform = original;
			layer.Visible = true;
			layer.SetProcess(true);
			_presentation.Tick(1);
		}
	}

	async Task CaptureClimateViews<T>(string prefix) where T : MapMode
	{
		await SelectMode<T>();
		await CaptureZoomViews(prefix, CheckContourSettings);
		_presentation.Modes.SelectParameter(7);
		await WaitFor(() => _presentation.DisplayedMode.Current.SelectedMonth == 7 && _presentation.StepBuild(0));
		await CaptureZoomViews(prefix + "-july", CheckContourSettings);
	}

	async Task CaptureZoomViews(string prefix, Action<WorldView, MapZoomLevel> check)
	{
		var facts = _presentation.DisplayedMode.Current.Facts;
		int focus = _presentation.DisplayedMode.Current switch
		{
			ElevationMode => facts.HeightM.AsSpan().IndexOf(facts.HeightM.Max()),
			OceanCurrentMode => Enumerable.Range(0, facts.Ball.CellDirs.Length)
				.Where(i => !facts.FinalLand[i] && facts.Ball.CellNeighbors[i].Any(j => facts.FinalLand[j]))
				.MaxBy(i => Math.Abs(facts.OceanCurrentWarmth[i]) * facts.OceanCurrentStrength[i]),
			WindMode => Enumerable.Range(0, facts.Ball.CellDirs.Length)
				.Where(i => facts.FinalDistToCoast[i] == 1).MaxBy(i => facts.Wind.Surface.AnnualSpeed[i]),
			TemperatureMode => Enumerable.Range(0, facts.Ball.CellDirs.Length)
				.Where(i => facts.FinalLand[i]).MinBy(i => Math.Abs((int)facts.EnvironmentByCell[i].Temperature - 3)),
			_ => Enumerable.Range(0, facts.Ball.CellDirs.Length)
				.Where(i => facts.EnvironmentByCell[i].Koppen.HasValue && facts.Rivers.IsRiver[i])
				.OrderByDescending(i => facts.Rivers.DischargeM3s(i)).First()
		};
		var camera = _viewport.GetCamera3D();
		var direction = facts.Ball.CellDirs[focus];
		var grid = _presentation.GetNode<MeshInstance3D>("WorldView/CellBorders");
		var view = _presentation.GetNode<WorldView>("WorldView");
		var layers = view.Current.Layers;
		double duration = Math.Max(layers.SurfaceRule.TransitionSeconds ?? view.ZoomTransitionSeconds,
			layers.Overlays.Max(rule => rule.TransitionSeconds ?? view.ZoomTransitionSeconds));
		foreach (var (level, ratio) in new[] { (MapZoomLevel.Far, 2.6f), (MapZoomLevel.Medium, 1.7f), (MapZoomLevel.Near, 1.12f) })
		{
			camera.Transform = new Transform3D(Basis.LookingAt(-direction, Vector3.Up), direction * (ratio * facts.Ball.Radius));
			_presentation.Tick(0);
			await WaitFor(() => _presentation.Zoom.Current == level && _presentation.StepBuild(0));
			string frame = level.ToString().ToLowerInvariant();
			if (level != MapZoomLevel.Far && duration > 0)
			{
				await Capture(frame + "-start");
				_presentation.Tick(duration / 2);
				await Capture(frame + "-half");
				_presentation.Tick(duration / 2);
			}
			else _presentation.Tick(duration);
			check(view, level);
			await Capture(frame);
		}

		async Task Capture(string name)
		{
			for (int i = 0; i < 4; i++) await NextFrame();
			RenderingServer.ForceDraw();
			using var image = _viewport.GetTexture().GetImage();
			string path = $"res://logs/{prefix}-{name}.png";
			if (image.SavePng(path) != Error.Ok) throw new InvalidOperationException($"保存地图预览失败 {path}");
			GD.Print($"[GPU] {name} focus={focus} gridVisible={grid.Visible} {path}");
		}
	}

	static void CheckFlowSettings(WorldView view, MapZoomLevel level)
	{
		var rule = view.Current.Layers.Overlays.OfType<FlowLayerRule>().Single();
		var flow = view.GetChildren().OfType<FlowParticleOverlay>().Single(layer => layer.Overlay == rule.Layer);
		var material = (ShaderMaterial)flow.MaterialOverride;
		using var density = material.GetShaderParameter("u_density");
		using var arc = material.GetShaderParameter("u_min_arc");
		if (!flow.Visible || flow.Multimesh == null || !Mathf.IsEqualApprox(density.AsSingle(), rule.Density.At(level)) ||
			!Mathf.IsEqualApprox(arc.AsSingle(), rule.MinimumArcRadians.At(level)) ||
			view.GetNode<MeshInstance3D>("RiverLines").Visible || view.GetNode<MeshInstance3D>("CellBorders").Visible)
			throw new InvalidOperationException($"{level} {rule.Layer} 流线参数或图层显隐错误");
		GD.Print($"[GPU] {level} {rule.Layer} density={density.AsSingle()} arc={arc.AsSingle()} lines={flow.Multimesh.InstanceCount} month={view.Current.SelectedMonth} kind={view.Current.VariantIndex}");
	}

	static void CheckContourSettings(WorldView view, MapZoomLevel level)
	{
		var field = view.GetChildren().OfType<BallView>().Single().ActiveField;
		var contours = view.GetNode<MeshInstance3D>("Contours");
		var rule = (ContourLayerRule)view.Current.Layers.RuleFor(MapOverlay.Contours);
		var spacing = rule.IntervalsFor(view.Current);
		if (field == null || view.GetNode<MeshInstance3D>("RiverLines").Visible ||
			view.GetNode<MeshInstance3D>("CellBorders").Visible ||
			contours.Visible != (level != MapZoomLevel.Far))
			throw new InvalidOperationException($"{level} {view.Current.Name}图层显隐错误");
		if (!contours.Visible) return;
		var material = (ShaderMaterial)contours.MaterialOverride;
		using var values = material.GetShaderParameter("field_values");
		using var strength = material.GetShaderParameter("minor_strength");
		using var intervals = material.GetShaderParameter("intervals");
		using var ink = material.GetShaderParameter("ink_gray");
		if (values.As<ImageTexture>() != field.Values || contours.Mesh != field.Mesh ||
			!ink.AsVector2().IsEqualApprox(new Vector2(rule.InkGray.Low, rule.InkGray.High)) ||
			intervals.AsVector2() != new Vector2(spacing.Major, spacing.Minor) ||
			!Mathf.IsEqualApprox(strength.AsSingle(), rule.MinorStrength.At(level)))
			throw new InvalidOperationException($"{level} 等值线未使用当前标量或配置");
		GD.Print($"[GPU] {level} contour intervals={intervals.AsVector2()} minor={strength.AsSingle()}");
	}

	static void CheckTerrainSettings(WorldView view, MapZoomLevel level)
	{
		var mode = view.Current;
		var ball = view.GetChildren().OfType<BallView>().Single();
		var terrain = (ShaderMaterial)ball.GetNode<MeshInstance3D>("NaturalTerrain").MaterialOverride;
		var surface = (TerrainSurfaceRule)mode.Layers.SurfaceRule;
		Check("coast_detail", surface.Coast);
		Check("relief_detail", surface.Relief);
		Check("vegetation_detail", surface.Vegetation);
		Check("regional_detail", surface.RegionalTexture);
		Check("local_detail", surface.LocalTexture);

		var grid = view.GetNode<MeshInstance3D>("CellBorders");
		if (grid.Visible || grid.Mesh != null || mode.Shows(MapOverlay.CellBorders, level) ||
			mode.Shows(MapOverlay.Villages, level))
			throw new InvalidOperationException($"{level} 自然地貌不能显示村庄或生成格界");
		var river = (ShaderMaterial)view.GetNode<MeshInstance3D>("RiverLines").MaterialOverride;
		var rule = (RiverLayerRule)mode.Layers.RuleFor(MapOverlay.Rivers);
		using var channels = river.GetShaderParameter("u_channel_visibility");
		var expected = new Vector3(rule.MainChannels.At(level), rule.RegionalTributaries.At(level), rule.MinorTributaries.At(level));
		if (!channels.AsVector3().IsEqualApprox(expected)) throw new InvalidOperationException($"{level} 河网分级与图层表不符");
		GD.Print($"[GPU] {level} natural terrain and river strengths verified, no grid or village markers");

		void Check(string name, MapZoomStrength strength)
		{
			using var value = terrain.GetShaderParameter(name);
			if (!Mathf.IsEqualApprox(value.AsSingle(), strength.At(level)))
				throw new InvalidOperationException($"{level} 地表参数 {name} 与图层表不符");
		}
	}

	// 月度河道样式单独验证，不要求任何正式地图模式同时提供月份选择和河网。
	sealed class MonthlyRiverMode(World.Logic.IWorldFactsSource source)
		: MapMode(new MapModeLayers(MapSurfaceLayer.LandAndSea, new RiverLayerRule()), source)
	{
		int _month;
		public override string Name => "月度河道检查";
		public override int SelectedMonth => _month;
		public override int ParameterIndex => _month;
		public override System.Collections.Generic.IReadOnlyList<string> ParameterOptions { get; } =
			Enumerable.Range(0, 13).Select(i => i.ToString()).ToArray();
		public override void SetParameter(int index) => _month = index;
		public override Color CellColorAt(int i) => Facts.FinalLand[i] ? Colors.White : Colors.Black;
	}

	async Task CheckRiverStyles()
	{
		await SelectMode<MonthlyRiverMode>();
		var river = _presentation.GetNode<MeshInstance3D>("WorldView/RiverLines");
		var mesh = river.Mesh;
		var material = (ShaderMaterial)river.MaterialOverride;
		using var binding = material.GetShaderParameter("u_river_styles");
		var texture = binding.As<ImageTexture>();
		using var annual = texture.GetImage();
		var annualPixels = annual.GetData();
		foreach (int month in new[] { 7, 0 })
		{
			_presentation.Modes.SelectParameter(month);
			await WaitFor(() => _presentation.DisplayedMode.Current.SelectedMonth == month && _presentation.StepBuild(0));
			using var active = material.GetShaderParameter("u_river_styles");
			if (!river.Visible || river.Mesh != mesh || active.As<ImageTexture>() != texture)
				throw new InvalidOperationException("换月时河道网格或样式纹理被替换。");
			using var image = texture.GetImage();
			if (image.GetData().AsSpan().SequenceEqual(annualPixels) != (month == 0))
				throw new InvalidOperationException("河流纹理没有随月份更新或恢复。");
		}
		GD.Print($"[GPU] river mesh and texture reused, annual restored, upload={annualPixels.Length / 1048576.0:F2}MiB");
	}

	async Task CheckOcclusion(BallView ball)
	{
		var camera = _viewport.GetCamera3D();
		var original = camera.Transform;
		var nodes = ball.GetNode<Node3D>("CellFields").GetChildren().OfType<MeshInstance3D>().ToArray();
		await Compare("default", "_hi");
		camera.Transform = new Transform3D(Basis.Identity, Vector3.Back * (1.02f * ball.Ball.Radius));
		await Compare("close", "_hi");
		camera.Transform = new Transform3D(Basis.LookingAt(Vector3.Down, Vector3.Back), Vector3.Up * (1.7f * ball.Ball.Radius));
		await Compare("pole", "_hi");
		ball.SetLodRatio(4f);
		camera.Transform = new Transform3D(Basis.LookingAt(Vector3.Left, Vector3.Up), Vector3.Right * (5f * ball.Ball.Radius));
		await Compare("far", "_lo");
		ball.SetLodRatio(_presentation.GetNode<WorldView>("WorldView").LodNearRatio);
		camera.Transform = original;
		_presentation.Tick(0);

		async Task Compare(string name, string suffix)
		{
			_presentation.Tick(0);
			var level = nodes.Where(node => node.Name.ToString().EndsWith(suffix, StringComparison.Ordinal)).ToArray();
			var hidden = level.Where(node => !node.Visible).ToArray();
			if (hidden.Length == 0 || hidden.Length == level.Length)
				throw new InvalidOperationException($"剔除检查未覆盖可见和隐藏的分块，视角 {name}");
			var actual = await ReadFrame();
			foreach (var node in hidden) node.Visible = true;
			var full = await ReadFrame();
			foreach (var node in hidden) node.Visible = false;
			if (!actual.AsSpan().SequenceEqual(full))
				throw new InvalidOperationException($"与全量渲染有像素差异，视角 {name}");
			GD.Print($"[GPU] {name} chunks={level.Length - hidden.Length}/{level.Length} pixels=identical");
		}
	}

	async Task<byte[]> ReadFrame()
	{
		for (int i = 0; i < 4; i++) await NextFrame();
		using var image = _viewport.GetTexture().GetImage();
		if (image == null || image.IsEmpty()) throw new InvalidOperationException("无法读取视口像素。");
		return image.GetData();
	}

	async Task SelectMode<T>() where T : MapMode
	{
		_presentation.Modes.SelectMode<T>();
		if (typeof(T) == typeof(WindMode))
		{
			_presentation.Modes.SelectParameter(6);
			_presentation.Modes.SelectVariant(1);
		}
		// Tick 独占本帧上传时间，零预算仅查询是否已完成。
		await WaitFor(() => _presentation.DisplayedMode.Current is T && _presentation.StepBuild(0), typeof(T).Name);
	}

	async Task WaitFor(Func<bool> ready, string stage = null)
	{
		var timer = Stopwatch.StartNew();
		long allocated = GC.GetTotalAllocatedBytes();
		var startPause = GC.GetTotalPauseDuration();
		double peak = 0, last = 0, pauseAtPeak = 0, publish = 0;
		while (!ready())
		{
			if (timer.Elapsed.TotalSeconds > 90) throw new TimeoutException("地图准备超时");
			await NextFrame();
			var previous = _presentation.DisplayedMode.Current;
			var pause = GC.GetTotalPauseDuration();
			long start = Stopwatch.GetTimestamp();
			_presentation.Tick(0);
			last = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
			if (!ReferenceEquals(previous, _presentation.DisplayedMode.Current)) publish = Math.Max(publish, last);
			if (last > peak)
			{
				peak = last;
				pauseAtPeak = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
			}
		}
		if (stage != null)
			GD.Print($"[GPU] {stage} ready={timer.ElapsedMilliseconds}ms peak_tick={peak:F2}ms gcAtPeak={pauseAtPeak:F2}ms " +
				$"publish={publish:F2}ms final_tick={last:F2}ms " +
				$"allocated={(GC.GetTotalAllocatedBytes() - allocated) / 1048576.0:F2}MiB " +
				$"total_gc={(GC.GetTotalPauseDuration() - startPause).TotalMilliseconds:F2}ms");
	}

	async Task Measure(string name)
	{
		var gpu = new double[Samples];
		var cpu = new double[Samples];
		var rid = _viewport.GetViewportRid();
		for (int i = -36; i < Samples; i++)
		{
			_presentation.Tick(0);
			await NextFrame();
			if (i < 0) continue;
			gpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
			cpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid);
		}
		System.Array.Sort(gpu);
		System.Array.Sort(cpu);
		int calls = _viewport.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.DrawCallsInFrame);
		int primitives = _viewport.GetRenderInfo(Viewport.RenderInfoType.Visible, Viewport.RenderInfo.PrimitivesInFrame);
		GD.Print($"[GPU] {name} gpu_p50={gpu[Samples / 2]:F3}ms gpu_p95={gpu[(int)(Samples * 0.95)]:F3}ms " +
			$"cpu_p50={cpu[Samples / 2]:F3}ms calls={calls} primitives={primitives} {MemoryReport()}");
		if (calls == 0 || gpu[Samples / 2] <= 0) throw new InvalidOperationException("视口未返回有效的 GPU 计时。");
	}

	static string MemoryReport()
	{
		static double MiB(Info key) => RenderingServer.GetRenderingInfo(key) / 1048576.0;
		return $"video={MiB(Info.VideoMemUsed):F1}MiB buffers={MiB(Info.BufferMemUsed):F1}MiB textures={MiB(Info.TextureMemUsed):F1}MiB";
	}

	SignalAwaiter NextFrame() => ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}
