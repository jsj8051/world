using System;
using System.Collections.Generic;
using Godot;
using World.Application.Components;
using World.Application.Layers;
using World.Application.MapViewing;
using World.Data;
using World.Logic;
using World.Render;

namespace World.Application.Civilization;

/// <summary>
/// 文明演化页的查看器内容：自然地图模式 + 自然图层 + 村庄图层，拾取详情追加村庄人口。
/// 复用共用查看器的内容工厂边界，不向查看器加入阶段分支。
/// </summary>
internal static class CivilizationMapViewerContent
{
	sealed class Stage : IMapLayerDataSource<WorldStage>
	{
		public WorldStage Current => WorldStage.CivilizationEvolution;
		public event Action Changed { add { } remove { } }
	}

	internal static MapViewerContent Create(IWorldFactsSource world, VillageLayerSource villages, Node overlayHost)
	{
		if (world == null) throw new ArgumentNullException(nameof(world));
		ArgumentNullException.ThrowIfNull(villages);
		if (overlayHost == null) throw new ArgumentNullException(nameof(overlayHost));

		var layers = new List<IMapLayer>(WorldMapLayers.CreateNatural())
		{
			new VillageLayerController(overlayHost, villages, new Stage()),
		};
		return new MapViewerContent(world, WorldGenMapModes.CreateAll(world), layers,
			(picked, mode) => DescribeSelection(world, villages, picked, mode));
	}

	static MapSelectionContent DescribeSelection(IWorldFactsSource world, VillageLayerSource villages,
		PickedCell? picked, MapMode mode)
	{
		MapSelectionContent content = CellInfoCardController.DescribeSelection(picked, mode, world);
		if (content == null || picked is not PickedCell cell) return content;
		if (!villages.TryGetPopulation(cell.CellId, out int population)) return content;
		string villageLine = $"村庄人口 {population:N0}";
		return new MapSelectionContent(content.CellId, content.Summary,
			$"{content.Details}\n{villageLine}", content.ExpansionCaption,
			$"{content.ExpandedDetails}\n{villageLine}");
	}
}
