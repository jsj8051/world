using System;
using System.Collections;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;
using static World.Tests.Program;

namespace World.Tests;

internal static class GeographyFlowTests
{
	static WorldFacts Full(Ball grid, WorldSpec spec) =>
		StaticWorldGenerator.Generate(grid, spec, style: StaticTerrainStyle.Regional).Facts;

	static string Signature(WorldFacts facts)
	{
		var map = WorldPublicationTests.Capture(facts);
		return WorldGenerationRegression.Fingerprint(new
		{
			map.Grid, map.Surface, map.Tectonics, map.Terrain, map.Environment, map.Hydrology, map.QueryIndex,
			facts.WaterAccessByCell, facts.Wind.Low.AnnualSpeed, facts.OceanCurrentStrength,
		});
	}

	static void Reuse(WorldFacts facts, string keep, string rebuild)
	{
		var steps = facts.Generation.Record.Steps.ToDictionary(s => s.Output);
		foreach (var id in keep.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			True(steps[id].Reason == "复用", $"{id} 应复用，实际 {steps[id].Reason}");
		foreach (var id in rebuild.Split(' ', StringSplitOptions.RemoveEmptyEntries))
			True(steps[id].Reason != "复用" && steps[id].Status == "完成", $"{id} 应重新执行");
	}

	internal static void Invalidation()
	{
		var grid = new Ball(1, 2);
		var spec = new WorldSpec { Seed = 42 };
		var session = new GeographySession(grid);
		var current = session.Generate(spec);
		True(Signature(current) == Signature(Full(grid, spec)), "保留阶段结果与普通生成一致");
		void Change(WorldAlgorithms choices, string keep, string changed)
		{
			spec.Algorithms = choices;
			current = session.Generate(spec);
			Reuse(current, keep, changed);
			True(Signature(current) == Signature(Full(grid, spec)), $"局部重算与全量生成不一致 {changed}");
		}
		Change(new() { Routing = new("lowest-neighbor") }, "plate crust terrain drain", "route carve climate hydrology");
		Change(spec.Algorithms with { Growth = new("isotropic") }, "plate", "crust terrain drain route carve");
		spec.Terrain.PlainsIncisionM += 7;
		Change(spec.Algorithms, "plate crust terrain drain route", "carve climate hydrology");
		spec.Climate.RainfallOffset = 1;
		Change(spec.Algorithms, "terrain route carve", "climate circulation hydrology biomes index access");
		Change(spec.Algorithms with { Runoff = new("annual") }, "carve climate circulation", "hydrology surface biomes index access");
		Change(spec.Algorithms with { Classification = new("annual") }, "climate hydrology surface index access circulation", "biomes environment");
		Change(spec.Algorithms with { Circulation = new("zonal") }, "climate hydrology biomes index access", "circulation");
		Change(spec.Algorithms with { Supply = new("rain-fed") }, "plate terrain route climate hydrology environment access", "evaluation");
		session.ReleaseStages();
		True(ReferenceEquals(session.Current, current), "释放保留项不会释放已发布世界");
		Change(spec.Algorithms, "", "plate terrain route climate hydrology environment access");
	}

	internal static void FreezeAndExternal()
	{
		var grid = new Ball(1, 2);
		var spec = new WorldSpec();
		var plan = new WorldGenerationPlan(spec, StaticTerrainStyle.Regional);
		var flow = new GeographyFlow(grid, plan, default);
		var (ground, cache) = flow.Run(GeographyFlow.Ground, retain: true);
		True(flow.Record.Steps.Select(s => s.Output).SequenceEqual(new[] { "plate", "crust", "terrain", "drain", "route", "carve" }),
			"定形不启动气候、环流和汇流");
		var initial = ((RoutedSurface)cache.Values.Find("route").Value).Routing;
		foreach (var route in new[] { initial, ground.Routing })
		foreach (object column in new object[] { route.Flow.Downstream, route.Flow.IsOcean, route.Flow.LandUpstreamFirst })
			True(column is not IList && !column.GetType().GetProperty("Item").CanWrite, "冻结路由无可写列");
		var standalone = new GeographyFlow(grid, plan, default);
		standalone.Run(GeographyFlow.Standalone);
		True(standalone.Record.Steps.Select(s => s.Output).SequenceEqual(new[] { "plate", "crust", "terrain", "standalone" }),
			"单独地形只到候选地表");
		var climate = ClimateResult.Calculate(ground.Terrain, ClimateModels.Default.Bind(new("regional"), spec.Climate, spec.Seed), default);
		var external = new GeographyFlow(grid, plan, default, new ClimateModels());
		external.Supply(ground, climate.Facts);
		var water = external.Run(GeographyFlow.Water).Result;
		True(external.Record.Steps.Select(s => s.Output).SequenceEqual(new[] { "carve", "climate", "hydrology" })
			&& water.Rivers.RunoffAccumKm3.SequenceEqual(Full(grid, spec).Rivers.RunoffAccumKm3), "外部气候只启动水文");
		Throws(() => external.Run(GeographyFlow.World), "外部局部来源不能拼装整图");
		var complete = flow.Run(GeographyFlow.World, cache).Result;
		Reuse(complete, "terrain route carve", "climate hydrology");
		Throws(() => new GeographyFlow(new Ball(1, 2), plan, default).Run(GeographyFlow.World, cache), "拒绝异网格缓存");
		Throws(() => new GeographyFlow(grid, plan, default).Supply(ground with { Routing = initial }), "初始路由不能冒充最终路由");
		Throws(() => ground.Routing.ForCarving(), "最终路由不能提供初始排水关系");
	}

	internal static void Contracts()
	{
		FlowPort<string> Port(string name, string unit = "米", string space = "格序一") => new(name, "高程", unit, space, "静态");
		var a = Port("a");
		var b = Port("b");
		var result = Port("result");
		var graph = new FlowDefinition();
		int calls = 0;
		void Source(FlowPort<string> port, string value) => graph.Add(port, [], () => ("source@1", value, _ => { calls++; return value; }));
		graph.Add(result, [a], () => ("surface@1", "", input => input.Read(a) + "!"));
		Throws(() => graph.Compile(result), "缺少输入");
		Source(a, "A");
		Source(b, "B");
		Throws(() => Source(a, "C"), "重复写入");
		Source(Port("mm", "毫米"), "C");
		Source(Port("other", space: "格序二"), "D");
		Throws(() => graph.Connect("result", "a", "mm"), "单位不符");
		Throws(() => graph.Connect("result", "a", "other"), "格序不符");
		graph.Connect("result", "a", "result");
		Throws(() => graph.Compile(result), "同周期循环");
		True(calls == 0, "拒绝非法计划前不得执行计算");
		graph.Connect("result", "a", "a");
		var first = graph.Compile(result).Execute(result, true, default);
		True(first.Result == "A!" && calls == 1, "只执行可达来源");
		graph.Connect("result", "a", "b");
		var second = graph.Compile(result, first.Cache);
		True(second.Steps.Select(s => s.Output.Id).SequenceEqual(new[] { "b", "result" })
			&& second.Execute(result, false, default).Result == "B!", "改接后依赖、实际结果一致");
		var all = Port("all");
		graph.Add(all, [a, b, result], () => ("join@1", "", i => i.Read(a) + i.Read(b) + i.Read(result)));
		var both = graph.Compile(all).Execute(all, true, default);
		graph.Connect("result", "a", "a");
		var reconnected = graph.Compile(all, both.Cache);
		True(reconnected.Steps.Where(s => s.Reuse).Select(s => s.Output.Id).SequenceEqual(new[] { "a", "b" })
			&& reconnected.Execute(all, false, default).Result == "ABA!", "改接只影响消费步骤和实际下游");
		graph.Connect("result", "a", "b");
		graph.Remove("a");
		graph.Remove("b");
		Source(b, "替换");
		True(graph.Compile(result).Execute(result, false, default).Result == "替换!", "移除无关步骤，替换同契约子流程");
	}

	internal static void DraftIsolation()
	{
		var grid = new Ball(1, 2);
		var draft = new WorldSpec();
		var frozen = draft.Copy();
		WorldFacts second = null;
		var first = StaticWorldGenerator.Generate(grid, draft, style: StaticTerrainStyle.Regional, report: signal =>
		{
			if (signal.StageId != "plate") return;
			draft.Algorithms = new() { Routing = new("lowest-neighbor"), Climate = new("latitude") };
			draft.Climate.RainfallOffset = -1;
			second = Full(grid, draft);
		}).Facts;
		first.Generation.Parameters.Climate.RainfallOffset = 3;
		True(first.Generation.Parameters.Climate.RainfallOffset == frozen.Climate.RainfallOffset
			&& first.Generation.Algorithms.Climate.Id == "regional" && second.Generation.Algorithms.Climate.Id == "latitude"
			&& Signature(first) == Signature(Full(grid, frozen)) && Signature(second) == Signature(Full(grid, draft)),
			"交错修改草稿与返回的参数副本不影响任务");
	}

	internal static void InvalidChoices()
	{
		var grid = new Ball(1, 2);
		void Reject(WorldSpec draft, string domain)
		{
			int started = 0;
			try { StaticWorldGenerator.Generate(grid, draft, style: StaticTerrainStyle.Regional, report: _ => started++); }
			catch (ArgumentException ex) when (ex.Message.Contains(domain) && started == 0) { return; }
			throw new Exception($"{domain} 未在计算前拒绝无效选择");
		}
		Reject(new() { Algorithms = new() { Routing = new("absent") } }, "水文/选路");
		Reject(new() { Algorithms = new() { Climate = new("regional", 2) } }, "气候/分区");
		Reject(new() { Algorithms = new() { Carving = new("none") } }, "地形/刻谷");
		Reject(new() { Climate = null }, "气候/区域分区");
		Reject(new() { OceanFloor = null }, "地形合成");
		StaticTerrainGenerator.Generate(grid, new WorldSpec { Climate = null });
	}

	internal static void Replay()
	{
		var grid = new Ball(1, 2);
		var spec = new WorldSpec { Algorithms = new() { Routing = new("lowest-neighbor"), Circulation = new("zonal") } };
		var flow = new GeographyFlow(grid, new WorldGenerationPlan(spec, StaticTerrainStyle.Regional), default);
		var first = flow.Run(GeographyFlow.World, timing: true).Result;
		var record = GenerationRecord.FromJson(first.Generation.Record.ToJson());
		var second = flow.Run(GeographyFlow.World).Result;
		True(record.TaskId == first.Generation.Record.TaskId && record.TaskId != second.Generation.Record.TaskId
			&& record.Layout == ContinentLayouts.Resolve(spec) && record.Layout != ContinentLayout.Auto
			&& record.Steps.All(s => s.Milliseconds >= 0) && second.Generation.Record.Steps.All(s => s.Milliseconds == null)
			&& record.Steps.Single(s => s.Output == "route").Rule == "lowest-neighbor@1", "记录按任务隔离并保留实际选择");
		var replay = StaticWorldGenerator.Replay(new Ball(1, 2), record).Facts;
		True(Signature(first) == Signature(second) && Signature(first) == Signature(replay)
			&& replay.CirculationAlgorithm == spec.Algorithms.Circulation, "重放和计时不改变地理结果");
		var missing = record.Steps.Select(s => s.Output == "hydrology" ? s with { Inputs = [] } : s).ToArray();
		Throws(() => StaticWorldGenerator.Replay(grid, record with { Steps = missing }), "缺少水文输入连接");
		Throws(() => StaticWorldGenerator.Replay(grid, record with
			{ Parameters = record.Parameters.Replace(",\"Version\":1", "") }), "缺少版本不能回退默认值");
		Throws(() => StaticWorldGenerator.Replay(grid, record with { CellOrder = "other" }), "格序不同");
		Throws(() => StaticWorldGenerator.Replay(grid, record with { Runtime = "" }), "未指定执行条件");
	}

	internal static void ReplaceClimate()
	{
		var grid = new Ball(1, 2);
		var a = new WorldSpec();
		var b = new WorldSpec { Algorithms = new() { Climate = new("latitude") } };
		var session = new GeographySession(grid);
		var first = session.Generate(a);
		var changed = session.Generate(b);
		var last = session.Generate(a);
		Reuse(changed, "plate terrain route carve", "climate circulation hydrology biomes");
		Reuse(last, "plate terrain route carve", "climate circulation hydrology biomes");
		True(first.HeightM == changed.HeightM && first.Rivers.Source.Routing == changed.Rivers.Source.Routing
			&& first.EnvironmentByCell.Zip(changed.EnvironmentByCell).Any(x => x.First.Temperature != x.Second.Temperature)
			&& Signature(changed) == Signature(Full(grid, b)) && Signature(first) == Signature(last),
			"纬向模型改变温度等级，保持地形和路由身份，切回原模型可复现");
		var onlyLatitude = new ClimateModels((new("latitude"), LatitudeClimateModel.Bind));
		GeographyFlow Restricted(WorldSpec spec) =>
			new(grid, new WorldGenerationPlan(spec, StaticTerrainStyle.Regional), default, onlyLatitude);
		Restricted(a).Run(GeographyFlow.Standalone);
		Throws(() => Restricted(a).Run(GeographyFlow.World), "明确指定缺失实现");
		True(Signature(Restricted(b).Run(GeographyFlow.World).Result) == Signature(changed)
			&& Signature(Full(grid, a)) == Signature(first), "移除区域实现不影响其他世界和纬向模型");
	}

	internal static void LatestCommit()
	{
		var grid = new Ball(1, 2);
		var session = new GeographySession(grid);
		var spec = new WorldSpec();
		var first = session.Generate(spec);
		string original = Signature(first);
		spec.Climate.RainfallOffset = 1;
		using var pause = new ManualResetEventSlim();
		using var resume = new ManualResetEventSlim();
		var older = Task.Run(() => session.Generate(spec, report: signal =>
		{
			if (signal.StageId != "climate") return;
			pause.Set();
			if (!resume.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
		}));
		WorldFacts latest;
		try
		{
			True(pause.Wait(TimeSpan.FromSeconds(15)), "旧任务到达气候步骤");
			True(session.Current == first && Signature(first) == original, "旧地图在重算期间保持有效");
			spec.Climate.RainfallOffset = -2;
			latest = session.Generate(spec);
		}
		finally { resume.Set(); }
		try { older.GetAwaiter().GetResult(); throw new Exception("迟到任务被发布"); }
		catch (OperationCanceledException) { }
		True(session.Current == latest && Signature(latest) == Signature(Full(grid, spec)), "只发布最新请求");
		using var stop = new CancellationTokenSource();
		var cancelled = spec.Copy();
		cancelled.Climate.RainfallOffset = 2;
		try
		{
			session.Generate(cancelled, cancellation: stop.Token, report: s => { if (s.StageId == "hydrology") stop.Cancel(); });
			throw new Exception("取消请求被发布");
		}
		catch (OperationCanceledException e) when (e.CancellationToken == stop.Token) { }
		Throws(() => session.Generate(new WorldSpec { Algorithms = new() { Runoff = new("absent") } }), "失败请求不能提交");
		True(session.Current == latest && Signature(first) == original, "失败和取消不影响当前或历史结果");
		Reuse(session.Generate(spec), "climate hydrology route", "world");
	}
}
