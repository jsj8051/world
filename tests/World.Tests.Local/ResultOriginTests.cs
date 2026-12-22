using System;
using System.Linq;
using System.Threading.Tasks;
using World.Data;
using World.Data.Maps;
using World.H3Grid;
using World.Logic;
using World.Utils;
using static World.Tests.WorldPublicationTests;

namespace World.Tests;

internal static class ResultOriginTests
{
	internal static void RejectsMixedRainfall()
	{
		var spec = new WorldSpec { Seed = 42 };
		var source = PrepareTerrain(new Ball(1, 2), spec);
		spec.Climate.RainfallOffset = -3;
		var dry = Task.Run(() => Calculate(source, spec)).GetAwaiter().GetResult();
		var published = dry.Publish(dry.Circulation);
		var original = published.Rivers.RunoffAccumKm3.ToArray();
		spec.Climate.RainfallOffset = 3;
		var wet = Task.Run(() => Calculate(source, spec)).GetAwaiter().GetResult();
		var other = wet.Publish(wet.Circulation);
		Program.True(published.HeightM == other.HeightM && !original.SequenceEqual(other.Rivers.RunoffAccumKm3),
			"复用原地形和路由，降水改变汇流");
		Program.True(published.Rivers.Source.Routing == source.Routing.Origin
			&& other.Rivers.Source.Routing == source.Routing.Origin
			&& source.Routing.Origin is { AfterCarving: true, Method.Id: "valley-confluence" }
			&& published.Rivers.Source.Rule == HydrologyAlgorithms.RegionalRunoffRule
			&& published.Rivers.Source.Climate.Inputs is RegionalClimateInputs { Seed: 42, RainfallOffset: -3 }
			&& other.Rivers.Source.Climate.Inputs is RegionalClimateInputs { RainfallOffset: 3 }, "共享最终路由并保存实际气候参数");
		var full = StaticWorldGenerator.Generate(source.Grid, spec, style: StaticTerrainStyle.Regional).Facts;
		Program.True(other.EnvironmentByCell.SequenceEqual(full.EnvironmentByCell)
			&& other.Rivers.Downstream.SequenceEqual(full.Rivers.Downstream)
			&& other.Rivers.IsRiver.SequenceEqual(full.Rivers.IsRiver)
			&& other.Rivers.RunoffAccumKm3.SequenceEqual(full.Rivers.RunoffAccumKm3)
			&& other.Rivers.SeasonalRunoffKm3.SequenceEqual(full.Rivers.SeasonalRunoffKm3)
			&& other.WaterAccessByCell.SequenceEqual(full.WaterAccessByCell)
			&& other.SpatialIndex.NearestRiverCell.SequenceEqual(full.SpatialIndex.NearestRiverCell)
			&& other.Wind.Low.Annual.SequenceEqual(full.Wind.Low.Annual), "复用上游结果与湿润条件从头执行一致");
		try
		{
			(wet with { Queries = dry.Queries }).Publish(wet.Circulation);
			throw new InvalidOperationException("错误接受了干湿批次混装");
		}
		catch (InvalidOperationException error) when (error.Message.Contains("水文") && error.Message.Contains("气候")) { }
		Program.True(original.SequenceEqual(published.Rivers.RunoffAccumKm3), "失败后旧结果仍可读且不变");
	}

	internal static void ChecksTerrainAndCirculationSources()
	{
		var grid = new Ball(1, 2);
		var spec = new WorldSpec();
		var plan = new WorldGenerationPlan(spec, StaticTerrainStyle.Regional);
		var flow = new GeographyFlow(grid, plan, default);
		var (ground, cache) = flow.Run(GeographyFlow.Ground, retain: true);
		var candidate = ((CandidateSurface)cache.Values.Find("terrain").Value).Terrain;
		var initial = ((RoutedSurface)cache.Values.Find("route").Value).Routing;
		Program.Throws(() => TerrainPipeline.Shape(new Ball(1, 2), candidate, initial, spec.Terrain.SeaLevelM,
			0, RiverbedShaping.Bind(plan.Settings.Algorithms, spec.Terrain), default), "拒绝另一网格的候选地形");
		var standalone = StaticTerrainGenerator.Generate(grid, spec).Terrain;
		Program.Throws(() => ClimateResult.Calculate(standalone, ClimateModels.Default.Bind(new("regional"), spec.Climate, spec.Seed), default),
			"单独地形不能冒充刻谷后地形");
		var parts = Prepare(grid, spec);
		var environment = parts.Environment;
		Program.Throws(() => new SurfaceMap(environment.Terrain.Geometry, parts.Queries.Surface.Lakes,
			spec.Terrain.SeaLevelM + 1), "不能在已定形地表上直接更换海平面");
		var circulation = ClimateAlgorithms.BindCirculation(new("regional"));
		var supplied = new ClimateFacts(environment.Terrain, new CellClimate[environment.Count]);
		Program.Throws(() => circulation(new ClimateGeography(environment.Terrain), supplied),
			"不能为缺少环流设置的外部气候绑定查询");
		var foreign = RegionalGeography.Build(new ClimateGrid(grid, standalone.Geometry.FinalLand), default);
		Program.Throws(() => foreign.Grid.ValidateTerrain(environment.Terrain.Geometry), "拒绝不同海陆掩码");
		Program.Throws(() => new EnvironmentView(environment.Terrain, environment.Climate, null),
			"完整环境缺少分类必须明确失败");
	}

	internal static void RejectsStaleClimate()
	{
		var spec = new WorldSpec();
		var source = PrepareTerrain(new Ball(1, 2), spec);
		var parts = Calculate(source, spec);
		var terrain = source.Terrain;
		var regions = terrain.Regions.ToArray();
		int land = terrain.Geometry.FinalLand.AsSpan().IndexOf(true);
		regions[land] = new TerrainRegion(regions[land].Form == Landform.Plain ? Landform.Hills : Landform.Plain,
			ElevationLevel.Lowland);
		var changed = new ClassifiedTerrain(terrain.Geometry, regions);
		var climate = parts.Environment.Climate;
		Program.Throws(() => HydrologyPipeline.Generate(source.Grid, changed, terrain.Geometry.SeaLevelM, climate,
			source.Routing, RegionalRunoff.Route, default), "同一高程改地貌后不能使用原气候汇流");
		Program.Throws(() => ClimateAlgorithms.BindCirculation(new("regional"))(new ClimateGeography(changed), climate), "环流拒绝异源地貌");
		var updated = Calculate(source with { Terrain = changed }, spec);
		updated.Publish(updated.Circulation);
	}

	internal static void RejectsStaleClassification()
	{
		var parts = Prepare(new Ball(1, 2), new WorldSpec());
		var surface = parts.Queries.Surface;
		var view = parts.Environment;
		int land = Enumerable.Range(0, view.Count).First(i => !surface[i].IsWater);
		var ids = Enumerable.Repeat(-1, view.Count).ToArray();
		ids[land] = 0;
		var lake = new LakeState
		{
			DepressionIdOf = ReadOnlyColumn.Own(ids), LakeOfBasin = ReadOnlyColumn.Own(new[] { 0 }),
			BasinIdOf = ReadOnlyColumn.Own(new[] { 0 }),
			SurfaceElevationM = ReadOnlyColumn.Own(new[] { surface.Terrain.HeightM[land] + 1 }),
		};
		var flooded = new SurfaceMap(surface.Terrain, lake, surface.SeaLevelM);
		WorldFacts PublishOnOriginalSurface(BiomeFacts biomes) =>
			(parts with { Environment = new EnvironmentView(view.Terrain, view.Climate, biomes) }).Publish(parts.Circulation);
		var stale = KoppenRegions.ClassifySurface(flooded, view.Climate, default);
		Program.True(flooded[land].IsWater && stale[land] == null, "原湖面淹没样本格");
		Program.Throws(() => PublishOnOriginalSurface(stale), "湖面退去后不能沿用原分类");
		var rewrapped = new SurfaceMap(surface.Terrain, surface.Lakes, surface.SeaLevelM);
		var fresh = KoppenRegions.ClassifySurface(rewrapped, view.Climate, default);
		Program.True(PublishOnOriginalSurface(fresh).EnvironmentByCell[land].Koppen != null, "新地表重算后可发布");
	}

	internal static void IsolatesImports()
	{
		var parts = Prepare(new Ball(1, 2), new WorldSpec());
		var snapshot = Capture(parts.Publish(parts.Circulation));
		var first = ImportedWorldFactsFactory.Build(snapshot).Facts;
		var second = ImportedWorldFactsFactory.Build(snapshot).Facts;
		var a = (EnvironmentView)first.EnvironmentByCell;
		Program.True(a.Terrain.Origin == TerrainOrigin.Imported && a.Climate.Inputs == null
			&& first.Rivers.Source is { Rule: null, Routing: null } && first.Rivers.Source.Climate == a.Climate
			&& second.Rivers.Source.Climate != a.Climate, "导入只恢复本次已保存的事实");
		Program.Throws(() => ClimateResult.Calculate(a.Terrain, ClimateModels.Default.Bind(new("regional"), new ClimateSpec(), 42), default),
			"导入没有提供完整的定形输入");
		Program.Throws(() => KoppenRegions.ClassifySurface(second.Surface, a.Climate, default),
			"共享冻结列也不能混用两次导入的状态");
		Program.True(first.HeightM == second.HeightM && a.SequenceEqual(second.EnvironmentByCell)
			&& a.SequenceEqual(snapshot.Environment.Cells), "导入隔离且原地图不变");
	}
}
