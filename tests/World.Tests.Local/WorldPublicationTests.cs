using System;
using System.Collections;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using World.Data;
using World.Data.Maps;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class WorldPublicationTests
{
	internal sealed record Parts(Ball Grid, PlateFacts Plates, TectonicInfluenceSet Tectonic,
		EnvironmentView Environment, FinalQueries Queries, ICirculation Circulation)
	{
		internal WorldFacts Publish(ICirculation circulation) =>
			new(Grid, Plates, Tectonic, Environment, Queries, circulation, EnvironmentRules.Viewing);
	}

	internal static Parts Prepare(Ball grid, WorldSpec spec) => Calculate(PrepareTerrain(grid, spec), spec);

	internal sealed record Upstream(Ball Grid, PlateFacts Plates, TectonicInfluenceSet Tectonic,
		ClassifiedTerrain Terrain, HydrologyRoutingPlan Routing);

	internal static Upstream PrepareTerrain(Ball grid, WorldSpec spec)
	{
		var flow = new GeographyFlow(grid, new WorldGenerationPlan(spec, StaticTerrainStyle.Regional), default);
		var (ground, cache) = flow.Run(GeographyFlow.Ground, retain: true);
		var plates = (GeneratedPlates)cache.Values.Find(GeographyFlow.Plates.Id).Value;
		var candidate = (CandidateSurface)cache.Values.Find(GeographyFlow.Candidate.Id).Value;
		return new Upstream(grid, plates.Facts, candidate.Tectonic, ground.Terrain, ground.Routing);
	}

	internal static Parts Calculate(Upstream source, WorldSpec spec)
	{
		var (grid, plates, tectonic, terrain, routing) = source;
		var (climate, geography) = ClimateResult.Calculate(terrain,
			ClimateModels.Default.Bind(new("regional"), spec.Climate, spec.Seed), default);
		var circulation = ClimateAlgorithms.BindCirculation(new("regional"))(geography, climate);
		var water = HydrologyPipeline.Generate(grid, terrain, spec.Terrain.SeaLevelM, climate, routing, RegionalRunoff.Route, default);
		var surface = new SurfaceMap(terrain.Geometry, water.Lakes, spec.Terrain.SeaLevelM);
		var biomes = KoppenRegions.ClassifySurface(surface, climate, default);
		var index = FinalSpatialIndex.Build(grid, terrain.Geometry, water.Rivers.IsRiver);
		return new Parts(grid, plates, tectonic, new EnvironmentView(terrain, climate, biomes),
			FinalQueries.Prepare(surface, water, index, default), circulation);
	}

	internal static void RejectsIncompleteAndMixedInputs()
	{
		var grid = new Ball(1, 2);
		var a = Prepare(grid, new WorldSpec());
		var other = Prepare(grid, new WorldSpec { Seed = 7 });
		var reversed = new Ball(1, 2, grid.CellIds.Reverse().ToArray());
		var b = Prepare(reversed, new WorldSpec());
		var facts = a.Publish(a.Circulation);
		Program.True(ReferenceEquals(facts.WaterAccessByCell, a.Queries.WaterAccess)
			&& facts.SpatialIndex == a.Queries.Index, "装配只转发已完成的淡水和索引结果");
		Program.Throws(() => (a with { Queries = null }).Publish(a.Circulation), "缺少最终结果不能补跑");
		Program.Throws(() => a.Publish(null), "缺少环流查询不能补跑");
		Program.Throws(() => (a with { Grid = reversed }).Publish(a.Circulation), "格数相同但格序相反");
		Program.Throws(() => (a with { Plates = b.Plates }).Publish(a.Circulation), "拒绝异序板块");
		Program.Throws(() => (a with { Tectonic = other.Tectonic }).Publish(a.Circulation), "拒绝异源构造场");
		Program.Throws(() => (a with { Queries = other.Queries }).Publish(a.Circulation), "同网格不同地表不可混用");
		Program.Throws(() => a.Publish(other.Circulation), "环流不能绑定另一个世界");
		var invalidSpec = new WorldSpec();
		invalidSpec.Terrain.SeaLevelM = float.NaN;
		Program.Throws(() => StaticWorldGenerator.Generate(grid, invalidSpec), "非有限海平面不能发布");
		var index = a.Queries.Index;
		var invalid = new FinalSpatialIndex(index.Terrain, index.RiverMask,
			ReadOnlyColumn<int>.Empty, index.NearestRiverDistHops);
		Program.Throws(() => FinalQueries.Prepare(a.Queries.Surface, a.Queries.Hydrology, invalid, default),
			"错误列长必须在取水计算之前拒绝");
		Program.Throws(() => FinalQueries.Prepare(a.Queries.Surface, a.Queries.Hydrology, other.Queries.Index, default),
			"等长异源索引不能参与取水");
	}

	internal static void PublishedColumnsAreReadOnly()
	{
		var ids = new Ball(2, 2).CellIds.ToArray();
		var grid = new Ball(2, 2, ids);
		var facts = StaticWorldGenerator.Generate(grid, new WorldSpec()).Facts;
		var savedId = ids[0];
		ids[0] = 0;
		var heights = facts.HeightM.ToArray();
		var terrain = TerrainFacts.FromHeight(grid, heights, facts.SeaLevelM);
		heights[0] = float.NaN;
		Program.True(grid.CellIds[0] == savedId && terrain.HeightM[0] == facts.HeightM[0],
			"外部格号与地形草稿的修改不影响已接收的列");
		var lines = facts.RiverLines;
		Program.True(lines.Lines.Count > 0, "样本必须覆盖嵌套河线");
		var wind = facts.Wind.Low.VectorsAt(3);
		foreach (object value in new object[] { grid.CellIds, grid.CellDirs, grid.Geo.LatDeg, grid.Vertices.Positions,
			grid.CellNeighbors, grid.CellNeighbors[0], facts.HeightM, facts.FinalLand, facts.Crust.Type,
			facts.Rivers.Downstream, facts.Rivers.IsRiver, facts.RiverTopology.Sources, lines.LineOutlet,
			lines.Lines, lines.Lines[0], lines.LineCells[0], wind, facts.Wind.Low.AnnualSpeed, facts.OceanCurrentStrength })
			Program.True(value is not IList && !value.GetType().GetProperty("Item").CanWrite,
				$"{value.GetType().Name} 必须同时保护数组与索引器");
		Program.True(ReferenceEquals(wind, facts.Wind.Low.VectorsAt(3))
			&& ReferenceEquals(facts.HeightM, facts.HeightM)
			&& lines.Lines[0].AsSpan().Overlaps(lines.Lines[0].AsSpan()), "重复读取不复制整列与内层点");
	}

	internal static GeographySnapshot Capture(WorldFacts facts) =>
		GeographySnapshotCapture.Capture(facts, Guid.NewGuid(), "发布", "", DateTimeOffset.UnixEpoch, "tests");

	internal static void CirculationOrderDoesNotAffectSnapshot()
	{
		var spec = new WorldSpec { Seed = 42 };
		var source = StaticWorldGenerator.Generate(new Ball(1, 2), spec).Facts;
		var before = Capture(source);
		var restored = ImportedWorldFactsFactory.Build(before).Facts;
		Program.True(ReferenceEquals(before.Terrain.HeightM.Column, source.HeightM)
			&& ReferenceEquals(restored.HeightM, before.Terrain.HeightM.Column)
			&& ReferenceEquals(restored.Rivers.Downstream, before.Hydrology.Rivers.Downstream.Column),
			"导入和保存可复用已冻结的同类型列");
		spec.Climate.ObliquityDeg = 0;
		spec.Climate.Prograde = !spec.Climate.Prograde;
		foreach (var kind in Enum.GetValues<WindKind>())
		{
			var generated = source.Wind.Get(kind);
			var imported = restored.Wind.Get(kind);
			for (int m = 12; m >= 0; m--)
				Program.True(imported.VectorsAt(m).AsSpan().SequenceEqual(generated.VectorsAt(m).AsSpan()),
					$"{kind} 第 {m} 月风矢量一致");
			Program.True(imported.AnnualSpeed.AsSpan().SequenceEqual(generated.AnnualSpeed.AsSpan()), "年均标量风速一致");
		}
		Program.True(source.OceanCurrentStrength.SequenceEqual(restored.OceanCurrentStrength)
			&& source.OceanCurrentDirection.SequenceEqual(restored.OceanCurrentDirection)
			&& source.OceanCurrentWarmth.SequenceEqual(restored.OceanCurrentWarmth), "按需洋流可从保存值复现");
		foreach (var after in new[] { Capture(source), Capture(restored) })
			Program.True(before.Environment.Encode().SequenceEqual(after.Environment.Encode())
				&& before.Environment.Circulation == after.Environment.Circulation
				&& before.Terrain.HeightM.SequenceEqual(after.Terrain.HeightM)
				&& before.Hydrology.Rivers.Downstream.SequenceEqual(after.Hydrology.Rivers.Downstream)
				&& before.QueryIndex.NearestRiverCell.SequenceEqual(after.QueryIndex.NearestRiverCell),
				"保存与环流读取的先后次序不影响权威列");
	}

	internal static void OnlyCurrentWorldCanPublish()
	{
		var grid = new Ball(1, 2);
		var spec = new WorldSpec { Seed = 7 };
		var reference = StaticWorldGenerator.Generate(grid, spec).Facts;
		var valid = StaticWorldGenerator.Generate(grid, spec, report: signal =>
		{
			if (signal.StageId != "plate") return;
			spec.Seed = 123;
			spec.Terrain.SeaLevelM = 1000;
		});
		Program.True(valid.Facts.HeightM.SequenceEqual(reference.HeightM)
			&& valid.Facts.EnvironmentByCell.SequenceEqual(reference.EnvironmentByCell), "回调修改外部配置不能改变生成中的世界");
		using var completed = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		using var discarded = new ManualResetEventSlim();
		var timeout = TimeSpan.FromSeconds(10);
		using var tasks = new LatestTask<IWorldFactsSource>(_ => discarded.Set());
		tasks.Start(token =>
		{
			var late = StaticWorldGenerator.Generate(grid, new WorldSpec { Seed = 42 }, token);
			completed.Set();
			if (!release.Wait(timeout)) throw new TimeoutException();
			return late;
		});
		Program.True(completed.Wait(timeout), "先发任务已完成计算但尚未交付");
		tasks.Start(_ => valid);
		release.Set();
		IWorldFactsSource published = null;
		Program.True(discarded.Wait(timeout) && SpinWait.SpinUntil(() => tasks.TryTake(out published), timeout)
			&& ReferenceEquals(valid, published), "过期地图不得覆盖当前世界");
		tasks.Start(token => StaticWorldGenerator.Generate(grid, new WorldSpec { Layout = (ContinentLayout)99 }, token));
		try
		{
			SpinWait.SpinUntil(() =>
			{
				if (!tasks.TryTake(out var result)) return false;
				published = result;
				return true;
			}, timeout);
			throw new InvalidOperationException("无效布局必须报告失败");
		}
		catch (ArgumentOutOfRangeException) { }
		Program.True(ReferenceEquals(published, valid), "失败后保留上一次有效结果");
	}

	internal static void InterleavedWorldsDiscardCancelledResults()
	{
		var ball = new Ball(1, 2);
		var spec = new WorldSpec { Seed = 42 };
		var reference = StaticWorldGenerator.Generate(ball, spec).Facts;
		using var stop = new CancellationTokenSource();
		using var reached = new ManualResetEventSlim();
		var cancelled = Task.Run(() => StaticWorldGenerator.Generate(ball, new WorldSpec { Seed = 7 }, stop.Token,
			report: signal =>
			{
				if (signal.StageId != "hydrology") return;
				reached.Set();
				if (!stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10))) throw new TimeoutException();
			}));
		try
		{
			Program.True(reached.Wait(TimeSpan.FromSeconds(10)), "另一个世界应到达水文阶段");
			var valid = StaticWorldGenerator.Generate(ball, spec, report: signal =>
			{
				if (signal.StageId == "climate") stop.Cancel();
			}).Facts;
			try
			{
				cancelled.GetAwaiter().GetResult();
				throw new InvalidOperationException("已取消的任务仍返回结果");
			}
			catch (OperationCanceledException error) when (error.CancellationToken == stop.Token) { }
			Program.True(reference.HeightM.SequenceEqual(valid.HeightM)
				&& reference.EnvironmentByCell.SequenceEqual(valid.EnvironmentByCell)
				&& reference.Rivers.Downstream.SequenceEqual(valid.Rivers.Downstream)
				&& reference.WaterAccessByCell.SequenceEqual(valid.WaterAccessByCell)
				&& reference.Wind.Free.Annual.SequenceEqual(valid.Wind.Free.Annual),
				"取消同网格上另一个种子的任务不影响本世界");
		}
		finally { stop.Cancel(); }
	}
}
