using System;
using System.Collections.Generic;
using Godot;
using World.Application.Components;
using World.Application.MapViewing;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class MapViewerTests
{
	sealed class SelectionSource : ICellSelectionSource
	{
		Action<PickedCell?> _picked;
		internal int Subscribers { get; private set; }
		public event Action<PickedCell?> CellPicked
		{
			add { _picked += value; Subscribers++; }
			remove { _picked -= value; Subscribers--; }
		}
		internal void Select(PickedCell? cell) => _picked?.Invoke(cell);
	}

	sealed class Mode : MapMode
	{
		public Mode() : base(new MapModeLayers(MapSurfaceLayer.Elevation)) { }
		public override string Name => "Custom";
		public override Color CellColorAt(int i) => default;
	}

	sealed class FactsSource : IWorldFactsSource
	{
		public WorldFacts Facts => null;
	}

	internal static void SelectionUsesInjectedContentAndReleasesSubscriptions()
	{
		var selection = new SelectionSource();
		var first = new Mode();
		var second = new Mode();
		var modes = new MapModeController(new MapMode[] { first, second });
		int descriptions = 0;
		MapMode describedMode = null;
		var presenter = new MapSelectionPresenter(selection, modes, (picked, mode) =>
		{
			descriptions++;
			describedMode = mode;
			return picked is PickedCell cell ? new MapSelectionContent(cell.CellId, "Custom", "", "", "") : null;
		});
		Program.True(selection.Subscribers == 1 && presenter.Content == null, "Selection binding must start empty.");
		selection.Select(new PickedCell { CellId = 42 });
		Program.True(presenter.Content?.Summary == "Custom" && ReferenceEquals(describedMode, first),
			"The viewer must use injected content, not geography formatting.");
		modes.SelectMode(1);
		Program.True(ReferenceEquals(describedMode, second), "Mode changes must refresh the current selection.");
		selection.Select(null);
		Program.True(presenter.Content == null, "Clearing selection must clear content.");
		presenter.Dispose();
		presenter.Dispose();
		int before = descriptions;
		selection.Select(new PickedCell { CellId = 99 });
		modes.SelectMode(0);
		Program.True(selection.Subscribers == 0 && descriptions == before && presenter.Content == null,
			"Disposal must detach both subscriptions and remain idempotent.");
	}

	internal static void SelectionFollowsMapOptions()
	{
		var source = StaticWorldGenerator.Generate(new Ball(1, 2f), new WorldSpec());
		var facts = source.Facts;
		var selection = new SelectionSource();
		var modes = new MapModeController(WorldGenMapModes.CreateAll(source));
		using var presenter = new MapSelectionPresenter(selection, modes, CellInfoCardController.DescribeSelection);
		int i = facts.FinalLand.AsSpan().IndexOf(true);
		var cell = new PickedCell { CellId = facts.Ball.CellIds[i], Index = i, Environment = facts.EnvironmentByCell[i],
			IsLand = true };
		selection.Select(cell);
		Program.True(presenter.Content.Primary == CellInfoCardFormatter.Terrain(facts.EnvironmentByCell[i].Terrain) && presenter.Content.Details.Contains("降水"),
			"地形卡应展示地貌及气候等级");
		for (int index = 0; index < modes.Modes.Count; index++)
		{
			modes.SelectMode(index);
			var mode = modes.Current;
			Program.True(presenter.Content.CellId == cell.CellId && presenter.Content.Heading.Contains(mode.Name) &&
				presenter.Content.Primary.Length > 0, $"{mode.Name} 切图后应保留点选并给出主读数");
			if (mode is ElevationMode)
				Program.True(presenter.Content.Primary == CellInfoCardFormatter.Elevation(cell.Environment.Elevation) &&
					!presenter.Content.Summary.Contains("海拔"), "海拔应提升为主读数");
			if (mode is not (TemperatureMode or PrecipitationMode)) continue;
			var level = (EnvironmentLevelMode)mode;
			string annual = level.LabelAt(i, 0);
			Program.True(presenter.Content.Primary == annual && presenter.Content.Heading.Contains("全年"),
				"全年应展示等级");
			modes.SelectParameter(7);
			string july = level.LabelAt(i, 7);
			Program.True(presenter.Content.Heading.Contains("7月") && presenter.Content.Primary == july &&
				presenter.Content.Details.Contains(annual), "同一格切换月份应以月值为主并保留全年对照");
		}
	}

	// 用固定的环流实现提供精确方向与强度，不改写已发布的月场。
	sealed class SampleCirculation : ICirculation
	{
		public ClassifiedTerrain Terrain { get; }
		public ClimateFacts Climate { get; }
		public AlgorithmChoice Algorithm => new("sample");
		public CirculationSettings Settings => Climate.Circulation.Value;
		public WindField Wind { get; }
		public OceanCurrentModel Ocean { get; }

		internal SampleCirculation(EnvironmentView environment, int cell)
		{
			Terrain = environment.Terrain;
			Climate = environment.Climate;
			var point = SpherePoint.At(Terrain.Geometry.Grid.CellDirs[cell]);
			ReadOnlyColumn<T> Field<T>(T value)
			{
				var data = new T[environment.Count];
				data[cell] = value;
				return ReadOnlyColumn.Own(data);
			}
			Wind = new WindField((kind, month) => new WindFrame(
				Field(kind == WindKind.Low && month == 6 ? point.East * 0.75f : Vector3.Zero), Field(0.5f)));
			Ocean = new OceanCurrentModel(Field(-point.South), Field(-0.4f), Field(0.25f));
		}
	}

	internal static void FlowReadings()
	{
		var parts = WorldPublicationTests.Prepare(new Ball(1, 2f), new WorldSpec());
		int i = parts.Queries.Surface.Terrain.FinalLand.AsSpan().IndexOf(false);
		var source = new FixedWorldFactsSource(parts.Publish(new SampleCirculation(parts.Environment, i)));
		var facts = source.Facts;
		var cell = new PickedCell { Index = i, CellId = facts.Ball.CellIds[i] };
		var wind = new WindMode(source);
		var annual = CellInfoCardController.DescribeSelection(cell, wind);
		Program.True(annual.Primary.Contains($"{0.5:P1}") && annual.Details.Contains("方向不明显"),
			"季风年矢量抵消仍应显示标量风速");
		wind.SetParameter(6);
		wind.SetVariant(1);
		var displayed = wind.Capture(facts);
		wind.SetVariant(2);
		wind.SetParameter(1);
		var june = CellInfoCardController.DescribeSelection(cell, displayed);
		Program.True(june.Heading.Contains("低空") && june.Heading.Contains("6月") &&
			june.Primary.Contains($"{0.75:P1}") && june.Details.Contains("吹向") && june.Details.Contains("东（90°）"),
			"点选只应使用已显示的月份与风层，并按流动方向读数");
		var ocean = new OceanCurrentMode(source);
		var cold = CellInfoCardController.DescribeSelection(cell, ocean);
		Program.True(cold.Primary.Contains("寒流") && cold.Primary.Contains($"{0.25:P1}") && cold.Details.Contains("北（0°）"),
			"洋流应使用相对强度与局部切平面流向");
		cell = new PickedCell { Index = i + 1, CellId = facts.Ball.CellIds[i + 1] };
		Program.True(CellInfoCardController.DescribeSelection(cell, ocean).Primary == "无洋流", "无流时不应误报寒流");
		cell.IsLand = true;
		Program.True(CellInfoCardController.DescribeSelection(cell, ocean).Primary == "陆地无洋流", "应区分陆地和静水");
	}

	internal static void HoverTracksStableCellAndDisplayedMode()
	{
		int reads = 0;
		var first = new Mode();
		var second = new Mode();
		var hover = new MapHoverPresenter((picked, mode) =>
		{
			reads++;
			return new MapSelectionContent(picked.Value.CellId, "位置") { Primary = mode == first ? "年均" : "7月" };
		});
		var a = new PickedCell { CellId = 1 };
		var b = new PickedCell { CellId = 2 };
		const MapZoomLevel zoom = MapZoomLevel.Medium;
		hover.Update(0, a, null, first, zoom);
		hover.Update(0.15, a, null, first, zoom);
		hover.Update(0.1, b, null, first, zoom);
		Program.True(hover.Update(0.1, b, null, first, zoom) == null && reads == 0,
			"跨格时重新计时，快速掠过不应查询详情");
		var shown = hover.Update(0.15, b, a.CellId, first, zoom);
		Program.True(shown?.Primary == "年均" && reads == 1, "固定一格时仍能速览另一格");
		Program.True(ReferenceEquals(shown, hover.Update(1, b, a.CellId, first, zoom)) && reads == 1,
			"鼠标停留时复用同一份提示");
		Program.True(hover.Update(0, b, a.CellId, first, MapZoomLevel.Far).Supplement == "" && reads == 1,
			"缩放时应直接更新信息量");
		Program.True(hover.Update(0, b, a.CellId, second, zoom).Primary == "7月" && reads == 2,
			"已显示的快照变化时应立即重读当前格");
		Program.True(hover.Update(1, b, b.CellId, second, zoom) == null, "固定的同一格不重复显示");
		hover.Update(0, a, null, second, zoom);
		hover.Update(1, null, null, second, zoom);
		Program.True(hover.Update(1, a, null, second, zoom) == null && reads == 2,
			"离开球体后再次进入需重新停留");
		hover.Reset();
		Program.True(hover.Update(1, a, null, second, zoom) == null && reads == 2,
			"禁用交互后不可沿用之前的停留时间");
	}

	internal static void HoverPrioritizesModeReadings()
	{
		var card = new MapSelectionContent(1, "海拔\n群系\n海陆\n坐标", "吹向", "展开", "完整列表")
			{ Heading = "风场 · 6月 · 低空", Primary = "相对风速 50%" };
		var far = MapHoverContent.From(card, MapZoomLevel.Far);
		var middle = MapHoverContent.From(card, MapZoomLevel.Medium);
		var near = MapHoverContent.From(card, MapZoomLevel.Near);
		Program.True(far.Heading == card.Heading && far.Primary == card.Primary && far.Supplement == "" &&
			middle.Supplement == "吹向" && near.Supplement == "吹向\n海拔\n群系",
			"先展示当前选项和主读数，再增加模式详情与局部摘要，展开列表仅用于点选");
		var plain = MapHoverContent.From(new MapSelectionContent(2, "首行\r\n\n次行"), MapZoomLevel.Medium);
		Program.True(plain.Primary == "首行" && plain.Supplement == "次行", "仅有摘要的自定义地图也可提供速览");
		Program.True(MapHoverContent.From(null, MapZoomLevel.Near) == null, "无读数不显示提示");
	}

	internal static void CompositionSnapshotsRegistrationsAndRejectsInvalidInputs()
	{
		var modes = new List<MapMode> { new Mode() };
		var layers = new List<IMapLayer>();
		var source = new FactsSource();
		var content = new MapViewerContent(source, modes, layers, (_, _) => null);
		modes.Clear();
		layers.Add(null);
		Program.True(content.Modes.Count == 1 && content.Layers.Count == 0 && ReferenceEquals(content.Source, source),
			"Composition must snapshot registrations but retain the source identity.");
		Program.Throws(() => new MapViewerContent(source, Array.Empty<MapMode>(), Array.Empty<IMapLayer>(), (_, _) => null),
			"Empty modes must be rejected.");
		Program.Throws(() => new MapViewerContent(source, content.Modes, layers, (_, _) => null),
			"Null layer registrations must be rejected.");
		Program.Throws(() => new MapViewerContent(source, content.Modes, Array.Empty<IMapLayer>(), null),
			"Missing detail providers must be rejected.");
	}
}
