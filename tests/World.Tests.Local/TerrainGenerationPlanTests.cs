using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class TerrainGenerationPlanTests
{
	internal static void PresetsResolveIndependentChoices()
	{
		var spec = new WorldSpec { Seed = 42 };
		foreach (var layout in Enum.GetValues<ContinentLayout>())
		{
			spec.Layout = layout;
			var fixedCoast = new WorldGenerationPlan(spec, StaticTerrainStyle.FixedCoast).Settings;
			var regional = new WorldGenerationPlan(spec, StaticTerrainStyle.Regional).Settings;
			Program.True(fixedCoast.Layout == regional.Layout && fixedCoast.Layout != ContinentLayout.Auto
				&& (layout == ContinentLayout.Auto || layout == fixedCoast.Layout), "预设不改变布局选择");
			Program.True(fixedCoast.Algorithms is { Growth.Id: "isotropic", Coast.Id: "fixed", Relief.Id: "base",
				Basins.Id: "standard", Routing.Id: "lowest-neighbor", Carving.Id: "valley", Alluvium.Id: "none", Deltas.Id: "none" },
				"固定岸线预设沿最低邻格排水，保留原有陆壳、海岸和地貌");
			Program.True(regional.Algorithms is { Growth.Id: "axis-guided", Coast.Id: "regional", Relief.Id: "regional",
				Basins.Id: "interior", Routing.Id: "valley-confluence", Carving.Id: "valley", Alluvium.Id: "bank", Deltas.Id: "extend" },
				"区域预设启用弧带生长、区域地貌、支流并口和沉积");
		}
		Program.Throws(() => new WorldGenerationPlan(spec, (StaticTerrainStyle)99), "未知预设不能退回默认方案");
		spec.Layout = (ContinentLayout)99;
		Program.Throws(() => new WorldGenerationPlan(spec, StaticTerrainStyle.Regional), "拒绝未知布局");
	}

	internal static void ArchipelagoDropBelongsToTerrain()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec
		{
			Seed = 123, Layout = ContinentLayout.Auto, ArchipelagoWeight = 1,
			EarthlikeWeight = 0, PangeaWeight = 0, ManyContinentsWeight = 0,
		};
		var plan = new WorldGenerationPlan(spec, StaticTerrainStyle.Regional);
		var plates = new GeographyFlow(ball, plan, default).Run(GeographyFlow.Plates).Result;
		var owner = plates.Facts.PlateOfCell.ToArray();
		var crust = plates.Facts.Crust.Type.ToArray();
		float[] Surface() => BaseSurface.Build(ball, spec.Seed, spec.Terrain, spec.OceanFloor,
			plates.Facts.Crust, plates.Layout).HeightM;
		var lowered = Surface();
		spec.Terrain.ArchipelagoBaseDropM = 0;
		var raised = Surface();
		var repeated = StaticTerrainGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional).Plate;
		Program.True(plates.Layout == ContinentLayout.Archipelago && repeated.Layout == plates.Layout
			&& owner.SequenceEqual(plates.Facts.PlateOfCell) && owner.SequenceEqual(repeated.Facts.PlateOfCell)
			&& crust.SequenceEqual(plates.Facts.Crust.Type) && crust.SequenceEqual(repeated.Facts.Crust.Type),
			"群岛偏移不影响自动布局、板块和陆壳，原板块可复用");
		Program.True(raised.Where((h, i) => h > lowered[i]).Any(), "同一板块关闭群岛偏移后陆面升高");
	}

	internal static void CarvingReusesDrainage()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 };
		var plan = new WorldGenerationPlan(spec, StaticTerrainStyle.Regional);
		var candidate = new GeographyFlow(ball, plan, default).Run(GeographyFlow.Candidate).Result.Terrain;
		var choices = plan.Settings.Algorithms;
		float sea = spec.Terrain.SeaLevelM;
		var surface = BasinDrainage.Shape(ball, candidate.HeightM.ToArray(), sea, choices.Basins.Id == "interior");
		var initial = HydrologyAlgorithms.BindRouting(choices.Routing)(ball, surface, sea);
		var drainage = initial.ForCarving();
		var original = surface.ToArray();
		var next = drainage.Downstream.ToArray();
		var ocean = drainage.IsOcean.ToArray();
		var order = drainage.LandUpstreamFirst.ToArray();
		var areas = drainage.UpstreamAreaKm2.ToArray();
		float incision = spec.Terrain.PlainsIncisionM;
		var carved = ValleyCarver.Carve(drainage, incision, true);
		var unchanged = ValleyCarver.Carve(drainage, 0, true);
		var repeated = ValleyCarver.Carve(drainage, incision, true);
		Program.True(!carved.SequenceEqual(original) && carved.SequenceEqual(repeated)
			&& !ReferenceEquals(carved, repeated) && unchanged.SequenceEqual(original)
			&& !drainage.ElevationM.Overlaps(unchanged) && surface.SequenceEqual(original),
			"同一路由多次刻谷生成独立地表，零强度保留原高程");
		var final = initial.OnCarvedSurface(carved);
		foreach (int cell in order)
		{
			int target = final.Flow.Downstream[cell];
			if (next[cell] < 0 || !ocean[next[cell]])
				Program.True(target == next[cell], "内陆下游和内流终点不得改道");
			if (target >= 0) Program.True(carved[cell] > carved[target], "每条边严格下降，不能成环");
		}
		Program.True(drainage.Downstream.SequenceEqual(next) && drainage.IsOcean.SequenceEqual(ocean)
			&& drainage.LandUpstreamFirst.SequenceEqual(order) && drainage.UpstreamAreaKm2.SequenceEqual(areas),
			"刻谷与最终选路不改写初始关系");
		spec.Terrain.PlainsIncisionM = 0;
		var zero = TerrainPipeline.Shape(ball, candidate, initial, sea, 0, RiverbedShaping.Bind(choices, spec.Terrain), default);
		Program.True(zero.Terrain.Geometry.HeightM.SequenceEqual(original) && zero.Routing.Flow.Downstream.SequenceEqual(next),
			"零强度保留疏通后的地表与路由");
	}

	internal static void RejectsStaleRoutingBeforeAccumulation()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		var height = GridConnectivity.HopsFrom(ball, i => i == 0).Select(d => (float)d).ToArray();
		var terrain = new ClassifiedTerrain(TerrainFacts.FromOwnedHeight(ball, height, 0),
			height.Select(h => h == 0 ? default : new TerrainRegion(Landform.Plain, ElevationLevel.Lowland)).ToArray());
		var climate = new ClimateFacts(terrain, new CellClimate[height.Length]);
		void Accumulate(HydrologyRoutingPlan plan) => HydrologyPipeline.Generate(ball, terrain, 0, climate, plan, RegionalRunoff.Route, default);
		var correct = new HydrologyRoutingPlan(ball, height, 0);
		Accumulate(correct);
		var foreign = new Ball(1, PlanetGeometry.ProductionRadius);
		Program.Throws(() => Accumulate(new HydrologyRoutingPlan(foreign, height, 0)), "格数相同的另一网格不能复用");
		Program.Throws(() => Accumulate(new HydrologyRoutingPlan(ball, height.ToArray(), 0)), "拒绝另一份等值高程");
		Program.Throws(() => Accumulate(new HydrologyRoutingPlan(ball, height, 1)), "拒绝另一海平面");
		height[0] = 100;
		Program.Throws(() => Accumulate(correct), "原地修改高程后旧路由必须失效");
		Program.True(correct.Flow.ElevationM[0] == 0, "选路时的高程不能随来源数组改变");
	}
}
