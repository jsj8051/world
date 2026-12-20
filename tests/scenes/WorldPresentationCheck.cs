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
			presentation.Initialize(source, WorldGenMapModes.CreateAll(source), null);
			Require(presentation.BuildProgress == 1f, "A presentation without UI or layers must finish building.");
			Require(presentation.Selection.InputEnabled, "Picking must be enabled after building.");
			Require(presentation.GetNode<WorldView>("WorldView").GetChildCount() == 1,
				"A bare world view must not create domain overlays.");
			presentation.BeginSwap();
			Require(!presentation.Selection.InputEnabled, "Swapping must disable picking.");
			presentation.EndSwap();
			Require(presentation.Selection.InputEnabled, "Ending a swap must restore picking.");
			presentation.SetInteractionEnabled(false);
			presentation.BeginSwap();
			presentation.EndSwap();
			Require(!presentation.Selection.InputEnabled, "Ending a swap must not enable a hidden page.");
			presentation.Modes.SelectMode(1);
			presentation.RebakeView();
			WaitForMode(presentation, mode => mode is ElevationMode);
			foreach (var layer in WorldMapLayers.CreateNatural()) presentation.AddLayer(layer);
			Require(presentation.GetNode<WorldView>("WorldView").GetChildCount() == 5,
				"Only explicitly injected layers should be attached to the view.");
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

	sealed class DisposableLayer : IMapLayer, IDisposable
	{
		internal int Disposals;
		public void SetContext(WorldFacts facts, MapMode mode) { }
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
		Require(viewer.Presentation.Selection.InputEnabled, "A shared viewer must enable picking after building.");
		Require(viewer.GetNode("Presentation/WorldView").GetChildCount() == 5, "Geography must explicitly supply natural layers.");
		CheckModeChanges(viewer.Presentation);
		bool rejected = false;
		try { viewer.Configure(content); }
		catch (InvalidOperationException) { rejected = true; }
		Require(rejected, "A viewer must reject repeated configuration instead of mixing sources.");
		viewer.SetActive(false);
		Require(!viewer.Presentation.Selection.InputEnabled && !viewer.GetNode<CanvasLayer>("Panels").Visible,
			"Hiding a viewer must hide panels and disable input together.");
		viewer.Presentation.Modes.SelectMode(7);
		viewer.Presentation.Modes.SelectParameter(11);
		viewer.ReleaseBindings();
		viewer.ReleaseBindings();
		rejected = false;
		try { viewer.SetActive(true); }
		catch (InvalidOperationException) { rejected = true; }
		Require(rejected, "A released viewer must not reactivate stale bindings.");
		viewer.Presentation.Modes.SelectMode(1);
		viewer.Presentation.Tick(0);
		Require(viewer.Presentation.DisplayedMode.Current is TerrainMode, "A released view must ignore late results.");
		viewer.Free();

		var custom = viewerScene.Instantiate<MapViewer>();
		AddChild(custom);
		var ownedLayer = new DisposableLayer();
		custom.Configure(new MapViewerContent(source, new MapMode[] { new TerrainMode(source) },
			new IMapLayer[] { ownedLayer }, (_, _) => null));
		WaitUntil(() => custom.Presentation.StepBuild(8), "reopening a viewer");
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

	static void CheckModeChanges(WorldPresentation presentation)
	{
		var view = presentation.GetNode<WorldView>("WorldView");
		var ball = view.GetChildren().OfType<BallView>().Single();
		var terrain = ball.GetNode<MeshInstance3D>("NaturalTerrain");
		var terrainMesh = terrain.Mesh;
		var cells = ball.GetNode<Node3D>("CellFields");
		Require(terrain.Visible && !cells.Visible && cells.GetChildCount() == 0,
			"Terrain should be ready before the first thematic mesh upload.");
		int published = 0;
		view.Changed += () => published++;
		var modes = presentation.Modes;
		var timer = Stopwatch.StartNew();
		modes.SelectMode(1);
		modes.SelectMode(5);
		modes.SelectParameter(1);
		modes.SelectParameter(7);
		GD.Print($"[PRESENTATION-CHECK] four requests submitted in {timer.Elapsed.TotalMilliseconds:F2} ms");
		Require(view.Current is TerrainMode && published == 0, "An unfinished map replaced the displayed mode.");
		WaitForMode(presentation, mode => mode is TemperatureMode { SelectedMonth: 7 });
		Require(published == 1 && cells.Visible && cells.GetChildCount() == 244 && !terrain.Visible,
			"Only the latest mode may be shown, with both levels of detail fully uploaded.");
		modes.SelectMode(2);
		modes.SelectVariant(1);
		WaitForMode(presentation, mode => mode is CrustMode { VariantIndex: 1 });
		modes.SelectMode(7);
		modes.SelectParameter(6);
		modes.SelectVariant(1);
		WaitForMode(presentation, mode => mode is WindMode { SelectedMonth: 6, VariantIndex: 1 });
		var wind = view.GetNode<MeshInstance3D>("WindFlow");
		var current = view.GetNode<MeshInstance3D>("CurrentFlow");
		Require(wind.Visible && wind.Mesh != null && !current.Visible, "The selected wind field was not uploaded.");
		modes.SelectMode(8);
		WaitForMode(presentation, mode => mode is OceanCurrentMode { ShowParticles: true });
		Require(!wind.Visible && current.Visible && current.Mesh != null, "Current and wind layers were mixed.");
		modes.SelectMode(0);
		WaitForMode(presentation, mode => mode is TerrainMode);
		Require(!current.Visible && !wind.Visible && !cells.Visible && terrain.Visible && terrain.Mesh == terrainMesh,
			"Returning to natural terrain should reuse the original sphere without stale overlays.");
	}

	static void WaitForMode(WorldPresentation presentation, Func<MapMode, bool> matches)
	{
		var timer = Stopwatch.StartNew();
		WaitUntil(() =>
		{
			presentation.Tick(0);
			return matches(presentation.DisplayedMode.Current) && presentation.StepBuild(5);
		}, presentation.Modes.Current.Name);
		GD.Print($"[PRESENTATION-CHECK] {presentation.Modes.Current.Name} ready in {timer.ElapsedMilliseconds} ms");
	}

	static void WaitUntil(Func<bool> ready, string stage)
	{
		var timer = Stopwatch.StartNew();
		while (!ready())
		{
			if (timer.Elapsed.TotalSeconds > 60) throw new TimeoutException(stage);
			Thread.Sleep(1);
		}
	}

	static void Require(bool condition, string message)
	{
		if (!condition) throw new InvalidOperationException(message);
	}
}
