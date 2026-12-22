using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using World.Data;
using World.Data.Work;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

internal sealed record CandidateSurface(TerrainCandidate Terrain, TectonicInfluenceSet Tectonic);
internal sealed record StandaloneSurface(GeneratedPlates Plates, ClassifiedTerrain Terrain);
internal sealed record RoutedSurface(TerrainCandidate Source, HydrologyRoutingPlan Routing);
internal sealed record ShapedTerrain(ClassifiedTerrain Terrain, HydrologyRoutingPlan Routing);

/// <summary>疏通后的高程独占保存，只把列交给选路计算。</summary>
internal sealed class DrainedSurface(TerrainCandidate source, float[] height)
{
	internal RoutedSurface Route(SelectDrainage route) => new(source, route(source.Grid, height, source.SeaLevelM));
}

/// <summary>同一份声明生成依赖视图、执行次序、失效判定与释放时点。静态生成不推进时间。</summary>
internal sealed class GeographyFlow
{
	static FlowPort<T> Port<T>(string id, string unit) where T : class =>
		new(id, typeof(T).Name, unit, "当前球面格序", "静态");
	internal static readonly FlowPort<PlatePartition> Partition = Port<PlatePartition>("plate", "板块号");
	internal static readonly FlowPort<GeneratedPlates> Plates = Port<GeneratedPlates>("crust", "壳型与边界");
	internal static readonly FlowPort<CandidateSurface> Candidate = Port<CandidateSurface>("terrain", "米与地貌等级");
	internal static readonly FlowPort<StandaloneSurface> Standalone = Port<StandaloneSurface>("standalone", "米与地貌等级");
	internal static readonly FlowPort<DrainedSurface> Drained = Port<DrainedSurface>("drain", "米");
	internal static readonly FlowPort<RoutedSurface> Initial = Port<RoutedSurface>("route", "初始下游格号");
	internal static readonly FlowPort<ShapedTerrain> Ground = Port<ShapedTerrain>("carve", "米与最终下游格号");
	internal static readonly FlowPort<ClimateResult> Climate = Port<ClimateResult>("climate", "有序等级");
	internal static readonly FlowPort<ICirculation> Circulation = Port<ICirculation>("circulation", "相对强度");
	internal static readonly FlowPort<HydrologyFacts> Water = Port<HydrologyFacts>("hydrology", "立方千米/年");
	internal static readonly FlowPort<SurfaceMap> Surface = Port<SurfaceMap>("surface", "相对水面米");
	internal static readonly FlowPort<BiomeFacts> Biomes = Port<BiomeFacts>("biomes", "柯本类型");
	internal static readonly FlowPort<EnvironmentView> Environment = Port<EnvironmentView>("environment", "逐格环境");
	internal static readonly FlowPort<FinalSpatialIndex> Index = Port<FinalSpatialIndex>("index", "格号与跳数");
	internal static readonly FlowPort<FinalQueries> Queries = Port<FinalQueries>("access", "淡水可达性");
	internal static readonly FlowPort<EnvironmentRules> Rules = Port<EnvironmentRules>("evaluation", "查询规则");
	internal static readonly FlowPort<WorldFacts> World = Port<WorldFacts>("world", "完整地图");
	static readonly FlowPort<TectonicInfluenceSet> Tectonic = Port<TectonicInfluenceSet>("tectonic", "构造影响");

	readonly Ball _grid;
	readonly WorldGenerationSettings _settings;
	readonly CancellationToken _token;
	readonly ClimateModels _models;
	readonly HashSet<string> _seedInputs = new();
	internal GenerationRecord Record { get; private set; }
	internal FlowDefinition Definition { get; } = new();

	internal GeographyFlow(Ball grid, WorldGenerationPlan plan, CancellationToken token, ClimateModels models = null)
	{
		_grid = grid ?? throw new ArgumentNullException(nameof(grid));
		_settings = plan.Settings;
		_models = models ?? ClimateModels.Default;
		_token = token;
		var spec = _settings.Parameters;
		DefineTerrain(spec);
		DefineEnvironment(spec);
	}

	static string Rule(AlgorithmChoice choice) => $"{choice.Id}@{choice.Version}";

	string SeededKey(FlowPort port, object inputs)
	{
		_seedInputs.Add(port.Id);
		return Key(inputs);
	}

	static string Key(object inputs) => JsonSerializer.Serialize(inputs);

	void DefineTerrain(WorldSpec spec)
	{
		var a = spec.Algorithms;
		var terrain = spec.Terrain;
		var seed = spec.Seed;
		Definition.Add(Partition, [], () =>
		{
			var p = spec.Plate;
			if (p == null || p.PlateCount < 1) throw new ArgumentException("板块/种子需要正数板块数量");
			return ("flood@1", SeededKey(Partition, new { seed, p.PlateCount, p.MinSpeed, p.MaxSpeed,
				p.BoundaryAmplitude, p.BoundaryWavelengthKm, p.BoundaryOctaves }),
				_ => new PlatePartition(_grid, seed, p));
		});
		Definition.Add(Plates, [Partition], () =>
		{
			var growth = CrustGrowthResistance.Bind(a.Growth);
			return (Rule(a.Growth), SeededKey(Plates, new { seed, _settings.Layout, spec.Plate.ContinentalRatio }),
				input => input.Read(Partition).Grow(seed, spec.Plate, _settings.Layout, growth));
		});
		Definition.Add(Candidate, [Plates], () =>
		{
			var shaping = SurfaceShaping.Bind(a.Coast, a.Relief, terrain, spec.OceanFloor);
			var parameters = terrain.Copy();
			parameters.PlainsIncisionM = 0; // 仅定形读取下切深度
			return ($"{Rule(a.Coast)}/{Rule(a.Relief)}", SeededKey(Candidate, new { seed, parameters, spec.OceanFloor }), input =>
			{
				var (candidate, tectonic) = TerrainPipeline.ComposeCandidate(_grid, input.Read(Plates), seed,
					terrain, spec.OceanFloor, shaping, _token);
				return new CandidateSurface(candidate, tectonic);
			});
		});
		Definition.Add(Tectonic, [Candidate], () => ("influence@1", "", input => input.Read(Candidate).Tectonic));
		Definition.Add(Standalone, [Plates, Candidate], () => ("standalone@1", "", input =>
		{
			var candidate = input.Read(Candidate).Terrain;
			var geometry = TerrainFacts.FromHeight(candidate.Grid, candidate.HeightM.AsSpan(), candidate.SeaLevelM);
			return new StandaloneSurface(input.Read(Plates),
				new ClassifiedTerrain(geometry, candidate.Regions.ToArray(), TerrainOrigin.Standalone));
		}));
		Definition.Add(Drained, [Candidate], () =>
		{
			bool interior = TerrainShaping.Enabled(a.Basins, "地形/盆地疏通", "standard", "interior");
			return (Rule(a.Basins), "", input =>
			{
				var candidate = input.Read(Candidate).Terrain;
				if (candidate.Grid != _grid || candidate.SeaLevelM != terrain.SeaLevelM)
					throw new ArgumentException("drain 候选地形网格或海平面不一致");
				return new DrainedSurface(candidate, BasinDrainage.Shape(_grid, candidate.HeightM.ToArray(),
					candidate.SeaLevelM, interior));
			});
		});
		Definition.Add(Initial, [Drained], () =>
		{
			var route = HydrologyAlgorithms.BindRouting(a.Routing);
			return (Rule(a.Routing), "", input => input.Read(Drained).Route(route));
		});
		Definition.Add(Ground, [Candidate, Initial], () =>
		{
			var shaping = RiverbedShaping.Bind(a, terrain);
			return ($"{Rule(a.Carving)}/{Rule(a.Alluvium)}/{Rule(a.Deltas)}", Key(terrain.PlainsIncisionM),
				input =>
				{
					var candidate = input.Read(Candidate).Terrain;
					var initial = input.Read(Initial);
					if (candidate != initial.Source) throw new ArgumentException("carve 的 terrain 与 route 来源不一致");
					return TerrainPipeline.Shape(_grid, candidate, initial.Routing,
						terrain.SeaLevelM, terrain.PlainsIncisionM, shaping, _token);
				});
		});
	}

	void DefineEnvironment(WorldSpec spec)
	{
		var a = spec.Algorithms;
		Definition.Add(Climate, [Ground], () =>
		{
			var calculate = _models.Bind(a.Climate, spec.Climate, spec.Seed);
			return (Rule(a.Climate), SeededKey(Climate, new { spec.Seed, spec.Climate }),
				input => ClimateResult.Calculate(input.Read(Ground).Terrain, calculate, _token));
		});
		Definition.Add(Circulation, [Climate], () =>
		{
			var bind = ClimateAlgorithms.BindCirculation(a.Circulation);
			return (Rule(a.Circulation), "", input =>
			{
				var result = input.Read(Climate);
				return bind(result.Geography, result.Facts);
			});
		});
		Definition.Add(Water, [Ground, Climate], () =>
		{
			var runoff = HydrologyAlgorithms.BindRunoff(a.Runoff);
			return (Rule(a.Runoff), "", input =>
			{
				var ground = input.Read(Ground);
				return HydrologyPipeline.Generate(_grid, ground.Terrain, ground.Terrain.Geometry.SeaLevelM,
					input.Read(Climate).Facts, ground.Routing, runoff, _token);
			});
		});
		Definition.Add(Surface, [Water], () => ("water-level@1", "", input =>
		{
			var water = input.Read(Water);
			return new SurfaceMap(water.Terrain, water.Lakes, water.Terrain.SeaLevelM);
		}));
		Definition.Add(Biomes, [Surface, Climate], () =>
		{
			var classify = KoppenRegions.Bind(a.Classification);
			return (Rule(a.Classification), "", input => classify(input.Read(Surface), input.Read(Climate).Facts, _token));
		});
		Definition.Add(Environment, [Climate, Biomes], () => ("environment@1", "", input =>
		{
			var climate = input.Read(Climate).Facts;
			return new EnvironmentView(climate.Terrain, climate, input.Read(Biomes));
		}));
		Definition.Add(Index, [Water], () => ("nearest@1", "", input =>
		{
			var water = input.Read(Water);
			return FinalSpatialIndex.Build(_grid, water.Terrain, water.Rivers.IsRiver);
		}));
		Definition.Add(Queries, [Surface, Water, Index], () => ("freshwater@1", "", input =>
			FinalQueries.Prepare(input.Read(Surface), input.Read(Water), input.Read(Index), _token)));
		Definition.Add(Rules, [], () =>
		{
			var rules = new EnvironmentRules(a.Monthly, a.Soil, a.Supply);
			return ($"{Rule(a.Monthly)}/{Rule(a.Soil)}/{Rule(a.Supply)}", "", _ => rules);
		});
		Definition.Add(World, [Plates, Tectonic, Circulation, Environment, Queries, Rules], () => ("publish@1", "", input =>
			new WorldFacts(_grid, input.Read(Plates).Facts, input.Read(Tectonic), input.Read(Environment),
				input.Read(Queries), input.Read(Circulation), input.Read(Rules), _settings.ForPublication())));
	}

	// 明确给定已定形的事实。地形和气候必须在规划前通过来源检查。
	internal void Supply(ShapedTerrain ground, ClimateFacts climate = null)
	{
		ground.Terrain.RequireGenerationInput();
		var geometry = ground.Terrain.Geometry;
		if (geometry.Grid != _grid) throw new ArgumentException("carve 外部地形网格不一致");
		if (ground.Terrain.Origin == TerrainOrigin.Carved && !ground.Routing.Origin.AfterCarving)
			throw new ArgumentException("carve 外部地形缺少定形后的路由");
		ground.Routing.ValidateSource(_grid, geometry.HeightM, geometry.SeaLevelM);
		climate?.ValidateTerrain(ground.Terrain);
		// 仅提供定形和气候不能证明板块与构造来源，禁止拼接成完整地图。
		Definition.Remove(World.Id);
		Definition.Remove(Ground.Id);
		Definition.Add(Ground, [], () => ("external-ground@1", Guid.NewGuid().ToString(), _ => ground));
		if (climate == null) return;
		Definition.Remove(Climate.Id);
		Definition.Add(Climate, [Ground], () => ("external-climate@1", Guid.NewGuid().ToString(),
			input => new ClimateResult(climate, new ClimateGeography(input.Read(Ground).Terrain))));
	}

	internal (T Result, GeographyCache Cache) Run<T>(FlowPort<T> target, GeographyCache previous = null,
		bool retain = false, Action<WorkSignal> report = null, bool timing = false,
		Guid? worldId = null, GenerationRecord replay = null) where T : class
	{
		_token.ThrowIfCancellationRequested();
		if (previous != null && previous.Grid != _grid) throw new ArgumentException("复用结果与当前格序不一致");
		_seedInputs.Clear();
		var plan = Definition.Compile(target, previous?.Values);
		replay?.ValidateConnections(plan);
		var uses = new List<string>();
		if (_settings.UsesAutomaticLayout) uses.Add("自动布局");
		foreach (var step in plan.Steps)
			if (_seedInputs.Contains(step.Output.Id)) uses.Add(step.Output.Id);
		string seedUses = string.Join(",", uses);
		if (replay != null && replay.SeedUses != seedUses) throw new ArgumentException("重放缺少实际种子用途");
		var log = new GenerationLog(plan, _grid, worldId ?? Guid.NewGuid(), _settings, seedUses, timing);
		try
		{
			var (result, cache) = plan.Execute(target, retain, _token, step =>
			{
				log.Start();
				if (!step.Reuse) Report(step.Output.Id, report);
			}, log.Complete, retainGoal: target.Id != World.Id);
			Record = log.Finish("完成");
			if (result is WorldFacts facts) facts.Generation.Attach(Record);
			return (result, retain ? new GeographyCache(_grid, cache) : null);
		}
		catch (Exception error)
		{
			Record = log.Finish(error is OperationCanceledException ? "取消" : "失败");
			throw;
		}
	}

	static void Report(string step, Action<WorkSignal> report)
	{
		if (report == null) return;
		string label = step switch
		{
			"plate" => "划分海陆与板块", "terrain" => "塑造海岸、山脉与河谷",
			"climate" => "计算冷暖、干湿与季节变化", "hydrology" => "生成河网与流域",
			"index" => "建立空间索引与淡水分区", _ => null,
		};
		if (label != null) report(WorkSignal.Started(step, label));
	}
}

internal sealed record GeographyCache(Ball Grid, FlowCache Values);
