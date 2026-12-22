using System;
using System.Diagnostics;
using System.Linq;
using Thread = System.Threading.Thread;
using Godot;
using World.Application.Geography;
using World.Application.MapViewing;
using World.UI.Components;
using World.Data;
using World.Logic;
using World.Render;

namespace World.Tests;

/// <summary>无界面验证展示装配、显式图层和交互门禁。</summary>
public partial class WorldPresentationCheck : Node
{
	public override void _Ready()
	{
		try
		{
			int resolution = OS.GetCmdlineUserArgs().Contains("--res4") ? 4 : 1;
			var source = new World.Application.Loading.WorldGenerationJob().Run(new WorldSpec(),
				new World.Application.Loading.WorldGenerationOptions(resolution), default).Source;
			GD.Print($"[PRESENTATION-CHECK] res={resolution} cells={source.Facts.Ball.CellIds.Length}");
			var presentation = GD.Load<PackedScene>("res://scenes/render/WorldPresentation.tscn").Instantiate<WorldPresentation>();
			AddChild(presentation);
			presentation.InitializeIncremental(source, WorldGenMapModes.CreateAll(source), null);
			Require(!presentation.Selection.InputEnabled, "Picking must stay disabled until the map is ready.");
			WaitUntil(() => presentation.StepBuild(8), "initial terrain without layers");
			Require(presentation.BuildProgress == 1f, "A presentation without UI or layers must finish building.");
			Require(presentation.Selection.InputEnabled, "Picking must be enabled after building.");
			Require(presentation.GetNode<WorldView>("WorldView").GetChildCount() == 1,
				"A bare world view must not create domain overlays.");
			presentation.SetInteractionEnabled(false);
			Require(!presentation.Selection.InputEnabled, "A hidden page must disable picking.");
			presentation.Modes.SelectMode<ElevationMode>();
			presentation.RebakeView();
			WaitForMode(presentation, mode => mode is ElevationMode);
			foreach (var layer in WorldMapLayers.CreateNatural()) presentation.AddLayer(layer);
			Require(presentation.GetNode<WorldView>("WorldView").GetChildCount() == 6,
				"Only explicitly injected layers should be attached to the view.");
			CheckOptionalGrid(presentation, source.Facts.Ball.Radius);
			presentation.Free();
			CheckSharedViewer(source);
			GD.Print("[PRESENTATION-CHECK] passed: initial terrain, rapid switching, overlays, rebake, input gates, disposal");
			GetTree().Quit(0);
		}
		catch (Exception error)
		{
			GD.PushError($"[PRESENTATION-CHECK] {error}");
			GetTree().Quit(1);
		}
	}

	sealed class UnreadySource : IWorldFactsSource
	{
		public WorldFacts Facts => null;
	}

	sealed class DisposableLayer : IMapZoomLayer, IDisposable
	{
		internal int Disposals;
		internal int Contexts;
		internal readonly System.Collections.Generic.List<MapZoomLevel> Levels = new();
		public MapOverlay Overlay { get; init; } = MapOverlay.Rivers;
		public void SetContext(WorldFacts facts, MapMode mode, bool enabled) => Contexts++;
		public void SetZoomLevel(MapZoomLevel level)
		{
			Require(Contexts > 0, "Zoom arrived before the first layer context.");
			Levels.Add(level);
		}
		public void UpdateCamera(Camera3D camera) { }
		public void Dispose() => Disposals++;
	}

	void CheckSharedViewer(IWorldFactsSource source)
	{
		var viewerScene = GD.Load<PackedScene>("res://scenes/components/MapViewer.tscn");
		var viewer = viewerScene.Instantiate<MapViewer>();
		AddChild(viewer);
		var content = GeographyMapViewerContent.Create(source);
		viewer.Configure(content);
		viewer.SetActive(true);
		var timer = Stopwatch.StartNew();
		WaitUntil(() => viewer.Presentation.StepBuild(8), "initial terrain");
		GD.Print($"[PRESENTATION-CHECK] terrain and rivers ready in {timer.ElapsedMilliseconds} ms");
		ReportMesh(viewer.GetNode<MeshInstance3D>("Presentation/WorldView/RiverLines"));
		Require(viewer.Presentation.Selection.InputEnabled, "A shared viewer must enable picking after building.");
		Require(viewer.GetNode("Presentation/WorldView").GetChildCount() == content.Layers.Count + 1, "Geography must explicitly supply natural layers.");
		var cachedWind = CheckModeChanges(viewer.Presentation);
		var ball = viewer.GetNode<WorldView>("Presentation/WorldView").GetChildren().OfType<BallView>().Single();
		var terrain = ball.GetNode<MeshInstance3D>("NaturalTerrain").Mesh;
		var chunk = ball.GetNode<Node3D>("CellFields").GetChild<MeshInstance3D>(0).Mesh;
		var ring = ball.GetNode<MeshInstance3D>(CellQuery.HighlightNodeName).Mesh;
		bool rejected = false;
		try { viewer.Configure(content); }
		catch (InvalidOperationException) { rejected = true; }
		Require(rejected, "A viewer must reject repeated configuration instead of mixing sources.");
		viewer.SetActive(false);
		Require(!viewer.Presentation.Selection.InputEnabled && !viewer.GetNode<CanvasLayer>("Panels").Visible,
			"Hiding a viewer must hide panels and disable input together.");
		viewer.Presentation.Modes.SelectMode<WindMode>();
		viewer.Presentation.Modes.SelectParameter(11);
		viewer.ReleaseBindings();
		viewer.ReleaseBindings();
		Require(!GodotObject.IsInstanceValid(cachedWind), "Releasing the viewer must release its cached wind mesh.");
		Require(!GodotObject.IsInstanceValid(terrain) && !GodotObject.IsInstanceValid(chunk) &&
			!GodotObject.IsInstanceValid(ring), "Releasing the viewer must release terrain, thematic meshes and selection.");
		rejected = false;
		try { viewer.SetActive(true); }
		catch (InvalidOperationException) { rejected = true; }
		Require(rejected, "A released viewer must not reactivate stale bindings.");
		viewer.Presentation.Modes.SelectMode<ElevationMode>();
		viewer.Presentation.Tick(0);
		Require(viewer.Presentation.DisplayedMode.Current is TerrainMode, "A released view must ignore late results.");
		viewer.Free();

		var custom = viewerScene.Instantiate<MapViewer>();
		AddChild(custom);
		var ownedLayer = new DisposableLayer();
		custom.Configure(new MapViewerContent(source, new MapMode[] { new TerrainMode(source) },
			new IMapLayer[] { ownedLayer }, (_, _) => null));
		var camera = custom.GetViewport().GetCamera3D();
		float radius = source.Facts.Ball.Radius;
		camera.Position = Vector3.Back * (3f * radius);
		WaitUntil(() => custom.Presentation.StepBuild(8), "reopening a viewer");
		CheckZoom(custom.Presentation, camera, radius, ownedLayer);
		Require(custom.GetNode("Presentation/WorldView").GetChildCount() == 1,
			"The shared viewer must not create geography layers when another composition omits them.");
		custom.Free();
		Require(ownedLayer.Disposals == 1, "The view must release owned non-node layers exactly once.");

		var failed = viewerScene.Instantiate<MapViewer>();
		AddChild(failed);
		var unattached = new DisposableLayer();
		rejected = false;
		try
		{
			failed.Configure(new MapViewerContent(new UnreadySource(), new MapMode[] { new TerrainMode(source) },
				new IMapLayer[] { unattached }, (_, _) => null));
		}
		catch (InvalidOperationException) { rejected = true; }
		Require(rejected && unattached.Disposals == 1, "Failed assembly must release unclaimed non-node layers.");
		failed.Free();
		Require(unattached.Disposals == 1, "Failed assembly must not release a layer twice.");
	}

	static void CheckZoom(WorldPresentation presentation, Camera3D camera, float radius, DisposableLayer initial)
	{
		Require(presentation.Zoom.Current == MapZoomLevel.Far && initial.Levels.SequenceEqual(new[] { MapZoomLevel.Far }),
			"The initial layer must receive the actual camera level once.");
		var late = new DisposableLayer { Overlay = MapOverlay.Villages };
		presentation.AddLayer(late);
		var displayed = presentation.DisplayedMode.Current;
		foreach (float ratio in new[] { 3f, 1.7f, 1.1f, 1.1f, 3f })
		{
			camera.Position = Vector3.Back * (ratio * radius);
			presentation.Tick(0);
		}
		var expected = new[] { MapZoomLevel.Far, MapZoomLevel.Medium, MapZoomLevel.Near, MapZoomLevel.Far };
		Require(initial.Levels.SequenceEqual(expected) && late.Levels.SequenceEqual(expected),
			"Initial and late layers must receive one update per zoom transition.");
		Require(initial.Contexts == 1 && late.Contexts == 1 && presentation.DisplayedMode.Current == displayed,
			"Zoom must preserve the surface and layer contexts.");
		presentation.ReleaseResources();
		camera.Position = Vector3.Back * (1.1f * radius);
		presentation.Tick(0);
		Require(presentation.Zoom.Current == MapZoomLevel.Far && initial.Levels.SequenceEqual(expected),
			"A released presentation must stop updating zoom.");
	}

	static MultiMesh CheckModeChanges(WorldPresentation presentation)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var ball = view.GetChildren().OfType<BallView>().Single();
		var terrain = ball.GetNode<MeshInstance3D>("NaturalTerrain");
		var terrainMesh = terrain.Mesh;
		var cells = ball.GetNode<Node3D>("CellFields");
		Require(terrain.Visible && !cells.Visible && cells.GetChildCount() == 0,
			"Terrain should be ready before the first thematic mesh upload.");
		view.SetHighlight(ball.Ball.CellIds[0]);
		var ring = ball.GetNode<MeshInstance3D>(CellQuery.HighlightNodeName);
		var ringMesh = ring.Mesh;
		view.SetHighlight(ball.Ball.CellIds[0]);
		Require(ringMesh != null && ring.Mesh == ringMesh, "Refreshing selection rebuilt a stationary ring.");
		view.SetHighlight(ball.Ball.CellIds[1]);
		Require(ring.Mesh != ringMesh && !GodotObject.IsInstanceValid(ringMesh), "The old ring was retained.");
		view.SetHighlight(null);
		int published = 0;
		var rivers = view.GetNode<MeshInstance3D>("RiverLines");
		var riverMesh = rivers.Mesh;
		view.Changed += () => published++;
		var modes = presentation.Modes;
		var timer = Stopwatch.StartNew();
		modes.SelectMode<ElevationMode>();
		modes.SelectMode<TemperatureMode>();
		modes.SelectParameter(6);
		// 先暂存纯白格面，再用风场海陆颜色覆盖，便于核对过期像素是否泄漏。
		view.SetMode(new GridMode());
		GD.Print($"[PRESENTATION-CHECK] four requests submitted in {timer.Elapsed.TotalMilliseconds:F2} ms");
		Require(view.Current is TerrainMode && published == 0, "An unfinished map replaced the displayed mode.");
		Require(!presentation.StepBuild(0) && presentation.Rendering.Status is
			{ Stage: MapRenderStage.Queued, Requested: GridMode, Displayed: TerrainMode },
			"A zero-budget query must preserve the last queued choice and displayed terrain.");
		WaitUntil(() =>
		{
			presentation.Tick(0);
			Require(terrain.Visible && !cells.Visible && view.Current is TerrainMode && published == 0,
				"Staging cell colors changed the visible surface or the active mode.");
			return ReadCellTexture(cells) != null;
		}, "stage first cell colors");
		var stagedColors = ReadCellTexture(cells);
		modes.SelectMode<WindMode>();
		modes.SelectParameter(7);
		WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 7 });
		Require(presentation.Rendering.Status == new MapRenderStatus(view.Current, view.Current, MapRenderStage.Ready),
			"The wind map must only report ready after its layers finish.");
		Require(ReadCellTexture(cells) == stagedColors, "Replacing a staged surface must reuse its texture.");
		// 无窗口后端的 ImageTexture.Update 不改变可回读像素，实际颜色在有渲染设备时验证。
		if (RenderingServer.GetRenderingDevice() != null)
		{
			using var image = stagedColors.GetImage();
			var expected = MapTextureData.CellColors(view.Current.Capture(view.Current.Facts), ball.Ball.CellIds.Length, default);
			Require(image != null && image.GetData().AsSpan().SequenceEqual(expected.Pixels),
				"Earlier grid colors were published with the new wind mode.");
			GD.Print("[PRESENTATION-CHECK] replacement surface pixels matched");
		}
		Require(riverMesh != null && !rivers.Visible && rivers.Mesh == riverMesh, "Wind must hide and retain the river mesh.");
		Require(published == 1 && cells.Visible && cells.GetChildCount() == 244 && !terrain.Visible,
			"Only the latest mode may be shown, with both levels of detail fully uploaded.");
		CheckLayerComposition(presentation, ball, terrain, cells);
		modes.SelectMode<ElevationMode>();
		WaitForMode(presentation, mode => mode is ElevationMode);
		CheckElevationZoom(presentation, ball, terrain);
		CheckClimateZoom<PrecipitationMode>(presentation, ball, month => (0, month == 0 ? 3000 : 400));
		CheckClimateZoom<TemperatureMode>(presentation, ball, _ => (-40, 40));
		modes.SelectMode<ElevationMode>();
		WaitForMode(presentation, mode => mode is ElevationMode);
		Require(ball.ActiveField.ColorScale.Palette == null, "Elevation must restore grayscale after a climate map.");
		CheckElevationZoom(presentation, ball, terrain);
		modes.SelectMode<WindMode>();
		modes.SelectParameter(6);
		modes.SelectVariant(1);
		WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 6, VariantIndex: 1 });
		Require(!view.GetNode<ContourOverlay>("Contours").Visible && ball.ActiveField == null && !rivers.Visible,
			"Wind must detach elevation contours and keep rivers hidden.");
		var wind = view.GetNode<MultiMeshInstance3D>("WindFlow");
		var current = view.GetNode<MultiMeshInstance3D>("CurrentFlow");
		Require(wind.Visible && wind.Multimesh != null && !current.Visible && !rivers.Visible,
			"Wind must only show the selected wind field.");
		ReportFlow(wind);
		var windMesh = wind.Multimesh;
		modes.SelectMode<OceanCurrentMode>();
		WaitForMode(presentation, mode => mode is OceanCurrentMode);
		Require(!wind.Visible && current.Visible && current.Multimesh != null && !rivers.Visible,
			"Ocean currents must be shown without wind or rivers.");
		ReportFlow(current);
		Require(wind.Multimesh == null, "A hidden flow must release its node reference.");
		modes.SelectMode<WindMode>();
		WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 6, VariantIndex: 1 });
		Require(wind.Visible && wind.Multimesh == windMesh && !current.Visible && current.Multimesh == null,
			"Returning to the same month should reuse the cached mesh.");
		if (ball.Ball.Res == 4)
		{
			modes.SelectParameter(7);
			WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 7 });
			Require(GodotObject.IsInstanceValid(windMesh), "The previous month should still fit.");
			modes.SelectParameter(8);
			WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 8 });
			Require(GodotObject.IsInstanceValid(windMesh), "Three compact wind fields should fit in the byte limit.");
			modes.SelectParameter(9);
			WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 9 });
			Require(!GodotObject.IsInstanceValid(windMesh), "The fourth full-resolution field must evict the oldest field.");
			windMesh = wind.Multimesh;
			Require(wind.Visible && windMesh != null, "Eviction invalidated the displayed wind mesh.");
		}
		modes.SelectMode<TerrainMode>();
		WaitForMode(presentation, mode => mode is TerrainMode);
		Require(rivers.Mesh == riverMesh && rivers.Visible, "Returning to terrain rebuilt the river mesh.");
		Require(!current.Visible && !wind.Visible && !cells.Visible && terrain.Visible && terrain.Mesh == terrainMesh,
			"Returning to natural terrain should reuse the original sphere without stale overlays.");
		CheckTerrainZoom(presentation, ball, terrain);
		return windMesh;
	}

	static void CheckElevationZoom(WorldPresentation presentation, BallView ball, MeshInstance3D terrain)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var contours = view.GetNode<ContourOverlay>("Contours");
		var field = ball.ActiveField;
		var camera = presentation.GetViewport().GetCamera3D();
		var original = camera.Transform;
		Require(field != null && !terrain.Visible && field.Mesh == terrain.Mesh && !ball.GetNode<Node3D>("CellFields").Visible,
			"Grayscale elevation must reuse the terrain triangles without cell boundaries.");
		var values = field.Values;
		foreach (var (ratio, lines) in new[] { (3f, false), (1.7f, true), (1.1f, true), (3f, false), (1.1f, true) })
		{
			camera.Position = Vector3.Back * (ratio * ball.Ball.Radius);
			presentation.Tick(view.ZoomTransitionSeconds);
			Require(field.Values == values && contours.Visible == lines && (!lines || contours.Mesh == field.Mesh) &&
				!view.GetNode<MeshInstance3D>("RiverLines").Visible && !view.GetNode<MeshInstance3D>("CellBorders").Visible,
				"Elevation zoom must preserve the field and only reveal contours.");
		}
		camera.Transform = original;
		presentation.Tick(view.ZoomTransitionSeconds);
		GD.Print("[PRESENTATION-CHECK] continuous elevation and contours passed");
	}

	static void CheckClimateZoom<T>(WorldPresentation presentation, BallView ball,
		Func<int, (float Min, float Max)> expectedRange) where T : MapMode
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var contours = view.GetNode<ContourOverlay>("Contours");
		var camera = presentation.GetViewport().GetCamera3D();
		var original = camera.Transform;
		var field = ball.ActiveField;
		var mesh = field.Mesh;
		presentation.Modes.SelectMode<T>();
		foreach (int month in new[] { 0, 7, 1, 0 })
		{
			presentation.Modes.SelectParameter(month);
			WaitForMode(presentation, selected => selected is T && selected.SelectedMonth == month);
			var values = field.Values;
			var mode = view.Current;
			Require(field.ColorScale.Palette != null &&
				(field.ColorScale.Minimum, field.ColorScale.Maximum) == expectedRange(month),
				$"{mode.Name} must use the correct color scale for month {month}.");
			foreach (float ratio in new[] { 2.6f, 1.7f, 1.12f })
			{
				camera.Position = Vector3.Back * (ratio * ball.Ball.Radius);
				presentation.Tick(view.ZoomTransitionSeconds);
				Require(view.Current == mode && ball.ActiveField == field && field.Mesh == mesh && field.Values == values &&
					contours.Visible == (ratio < 2.6f) && (!contours.Visible || contours.Mesh == mesh) &&
					!view.GetNode<MeshInstance3D>("RiverLines").Visible && !view.GetNode<MeshInstance3D>("CellBorders").Visible,
					$"{mode.Name} zoom must preserve the month, reuse the field and only reveal contours.");
			}
		}
		camera.Transform = original;
		presentation.Tick(view.ZoomTransitionSeconds);
		GD.Print($"[PRESENTATION-CHECK] annual and monthly {typeof(T).Name} contours passed");
	}

	static Texture2D ReadCellTexture(Node3D cells)
	{
		if (cells.GetChildCount() == 0) return null;
		var material = (ShaderMaterial)cells.GetChild<MeshInstance3D>(0).GetActiveMaterial(0);
		using var colors = material.GetShaderParameter("cell_colors");
		return colors.As<Texture2D>();
	}

	static void CheckTerrainZoom(WorldPresentation presentation, BallView ball, MeshInstance3D terrain)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var borders = view.GetNode<MeshInstance3D>("CellBorders");
		var rivers = view.GetNode<MeshInstance3D>("RiverLines");
		var camera = presentation.GetViewport().GetCamera3D();
		var original = camera.Transform;
		var surface = terrain.Mesh;
		var riverMesh = rivers.Mesh;
		var mode = view.Current;
		Require(rivers.MaterialOverride.RenderPriority == mode.Layers.RuleFor(MapOverlay.Rivers).DrawOrder,
			"Prepared river material must use the mode's draw order.");
		foreach (float ratio in new[] { 3f, 1.7f, 1.1f, 3f, 1.1f })
		{
			camera.Position = Vector3.Back * (ratio * ball.Ball.Radius);
			for (int step = 0; step < 2; step++)
			{
				presentation.Tick(view.ZoomTransitionSeconds / 2);
				Require(!borders.Visible && borders.Mesh == null && !mode.Shows(MapOverlay.Villages, view.Zoom.Current),
					"Natural terrain must keep grid and village layers disabled during zoom.");
				Require(terrain.Mesh == surface && rivers.Visible && rivers.Mesh == riverMesh && mode == view.Current,
					"Terrain zoom must preserve the surface and river mesh.");
			}
		}
		camera.Transform = original;
		presentation.Tick(view.ZoomTransitionSeconds);
		GD.Print("[PRESENTATION-CHECK] natural terrain zoom without grid or village markers passed");
	}

	sealed class GridMode() : MapMode(new MapModeLayers(MapSurfaceLayer.Elevation,
		new MapOverlayRule(MapOverlay.CellBorders) { DrawOrder = 5, Opacity = new(0, 0, 0.27f) }))
	{
		public override string Name => "格界检查";
		public override Color CellColorAt(int i) => Colors.White;
	}

	static void CheckOptionalGrid(WorldPresentation presentation, float radius)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var borders = view.GetNode<MeshInstance3D>("CellBorders");
		var camera = presentation.GetViewport().GetCamera3D();
		var original = camera.Transform;
		var mode = new GridMode();
		view.SetMode(mode);
		WaitForMode(presentation, selected => selected is GridMode);
		Require(!borders.Visible && borders.Mesh == null, "Grid should be prepared on demand.");
		camera.Position = Vector3.Back * (1.1f * radius);
		WaitForMode(presentation, selected => selected is GridMode);
		var grid = borders.Mesh;
		Require(borders.Visible && grid != null, "A mode requesting cell borders should receive a mesh.");
		var rule = mode.Layers.RuleFor(MapOverlay.CellBorders);
		double half = (rule.TransitionSeconds ?? view.ZoomTransitionSeconds) / 2;
		float opacity = rule.Opacity.Near;
		float GridOpacity()
		{
			using var value = ((ShaderMaterial)borders.MaterialOverride).GetShaderParameter("u_layer_opacity");
			return value.AsSingle();
		}
		Require(borders.MaterialOverride.RenderPriority == rule.DrawOrder,
			"Prepared grid material must use the mode's draw order.");
		presentation.Tick(half);
		Require(Mathf.IsEqualApprox(GridOpacity(), opacity / 2), "Prepared grid must fade in from zero.");
		presentation.Tick(half);
		Require(Mathf.IsEqualApprox(GridOpacity(), opacity), "Grid failed to finish fading in.");
		camera.Position = Vector3.Back * (3f * radius);
		presentation.Tick(half);
		Require(borders.Visible && Mathf.IsEqualApprox(GridOpacity(), opacity / 2),
			"Grid should stay active until fade-out completes.");
		presentation.Tick(half);
		Require(!borders.Visible, "Far view must hide the optional grid.");
		camera.Position = Vector3.Back * (1.1f * radius);
		presentation.Tick(2 * half);
		Require(borders.Visible && borders.Mesh == grid, "Returning to near view must reuse the grid.");
		camera.Transform = original;
		presentation.Tick(2 * half);
		Require(!borders.Visible, "Medium view must hide cell borders.");
		GD.Print("[PRESENTATION-CHECK] optional grid fade and reuse passed");
	}

	static void CheckLayerComposition(WorldPresentation presentation, BallView ball, MeshInstance3D terrain, Node3D cells)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var wind = view.GetNode<MultiMeshInstance3D>("WindFlow");
		var ocean = view.GetNode<MultiMeshInstance3D>("CurrentFlow");
		var rivers = view.GetNode<MeshInstance3D>("RiverLines");
		var camera = presentation.GetViewport().GetCamera3D();
		var original = camera.Transform;
		var displayed = view.Current;
		var riverMesh = rivers.Mesh;
		var windMesh = wind.Multimesh;
		foreach (float ratio in new[] { 1.1f, 3f, 1.7f })
		{
			camera.Position = Vector3.Back * (ratio * ball.Ball.Radius);
			presentation.Tick(view.ZoomTransitionSeconds);
			Require(view.Current == displayed && !terrain.Visible && cells.Visible && wind.Visible && !ocean.Visible &&
				!rivers.Visible && riverMesh != null && rivers.Mesh == riverMesh && !view.GetNode<MeshInstance3D>("CellBorders").Visible &&
				windMesh != null && wind.Multimesh == windMesh,
				"Wind must reuse flow paths across zoom levels and keep rivers and cell borders hidden.");
		}
		camera.Transform = original;
		presentation.Tick(0);
		GD.Print("[PRESENTATION-CHECK] fixed wind layers across near, far and medium zoom passed");
	}

	static void WaitForMode(WorldPresentation presentation, Func<MapMode, bool> matches)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var ball = view.GetChildren().OfType<BallView>().Single();
		var polls = new System.Collections.Generic.List<double>(2048);
		double peak = 0, peakPublish = 0, pauseAtPeak = 0;
		int chunksAtPeak = 0;
		long allocated = GC.GetTotalAllocatedBytes();
		var timer = Stopwatch.StartNew();
		WaitUntil(() =>
		{
			int before = ball.UploadedChunks;
			var previous = view.Current;
			var pause = GC.GetTotalPauseDuration();
			long start = Stopwatch.GetTimestamp();
			presentation.Tick(0);
			double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
			polls.Add(elapsed);
			if (!ReferenceEquals(view.Current, previous)) peakPublish = Math.Max(peakPublish, elapsed);
			if (elapsed > peak)
			{
				peak = elapsed;
				chunksAtPeak = ball.UploadedChunks - before;
				pauseAtPeak = (GC.GetTotalPauseDuration() - pause).TotalMilliseconds;
			}
			return matches(presentation.DisplayedMode.Current) && presentation.StepBuild(0);
		}, presentation.Modes.Current.Name);
		GD.Print($"[PRESENTATION-CHECK] {presentation.Modes.Current.Name} ready in {timer.ElapsedMilliseconds} ms");
		polls.Sort();
		GD.Print($"[UPLOAD] {presentation.Modes.Current.Name} ticks={polls.Count} p95={polls[(polls.Count - 1) * 95 / 100]:F2} " +
			$"peak={peak:F2} chunksAtPeak={chunksAtPeak} gcAtPeak={pauseAtPeak:F2} publish={peakPublish:F2} " +
			$"allocated={(GC.GetTotalAllocatedBytes() - allocated) / 1048576.0:F1}MiB");
	}

	static void ReportFlow(MultiMeshInstance3D node)
	{
		var instances = node.Multimesh;
		var mesh = (ArrayMesh)instances.Mesh;
		using var binding = ((ShaderMaterial)node.MaterialOverride).GetShaderParameter("u_flow_points");
		var texture = binding.As<TextureLayered>();
		Require(instances.InstanceCount > 0 && mesh.GetSurfaceCount() == 1 && texture != null, "Incomplete flow resources.");
		int vertices = mesh.SurfaceGetArrayLen(0);
		long samples = (long)texture.GetWidth() * texture.GetHeight() * texture.GetLayers() * 16;
		long bytes = samples + vertices * 12L + instances.InstanceCount * 64L;
		GD.Print($"[PRESENTATION-CHECK] {node.Name} lines={instances.InstanceCount} template={vertices} " +
			$"pages={texture.GetLayers()} payload={bytes / 1048576.0:F2} MiB");
	}

	static void ReportMesh(MeshInstance3D node)
	{
		if (node.Mesh is not ArrayMesh mesh) return;
		int total = 0, largest = 0;
		long indices = 0;
		for (int i = 0; i < mesh.GetSurfaceCount(); i++)
		{
			int count = mesh.SurfaceGetArrayLen(i);
			total += count;
			indices += Math.Max(0, mesh.SurfaceGetArrayIndexLen(i));
			largest = Math.Max(largest, count);
		}
		double mib = (56L * total + 4L * indices) / (1024.0 * 1024.0);
		GD.Print($"[PRESENTATION-CHECK] {node.Name} vertices={total} largest={largest} surfaces={mesh.GetSurfaceCount()} payload={mib:F1} MiB");
		Require(total > 0 && largest <= RibbonMeshBuilder.VertexLimit, "An overlay exceeded its upload batch limit.");
	}

	static void WaitUntil(Func<bool> ready, string stage)
	{
		var timer = Stopwatch.StartNew();
		double peak = 0;
		while (true)
		{
			long start = Stopwatch.GetTimestamp();
			bool done = ready();
			peak = Math.Max(peak, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
			if (done) break;
			if (timer.Elapsed.TotalSeconds > 60) throw new TimeoutException(stage);
			Thread.Sleep(1);
		}
		GD.Print($"[PRESENTATION-CHECK] {stage} peak main-thread poll={peak:F2} ms");
	}

	static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
