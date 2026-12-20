using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;
using SculptingResult = World.Data.WorldSculptingRoundResult<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>注册生产雕刻模块，将每轮持久地表和展示快照一起交给应用层提交。</summary>
internal sealed class WorldSculptingGeneration
{
	readonly Ball _ball;
	readonly WorldSculptingSession<WorldSculptingState, WorldSculptingModuleOutput> _session;
	readonly WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput> _statePipeline;

	internal long CompletedRounds => _session.CompletedRounds;
	internal sealed record Candidate(SculptingResult Round, WorldGenSimulation.State Presentation);

	internal WorldSculptingGeneration(WorldFacts initial, WorldSpec spec, IReadOnlyList<PlateRotation> rotations = null)
		: this(initial.Ball, WorldSculptingStateFactory.FromFacts(initial, Guid.NewGuid()), initial.Plates, spec, rotations)
	{
	}

	internal WorldSculptingGeneration(Ball ball, PlatePipeline plate, TerrainPipeline terrain, WorldSpec spec)
		: this(ball, WorldSculptingStateFactory.FromSurface(ball, plate.Plates, plate.PlateOfCell,
			plate.Crust, terrain.HeightM, spec.Terrain.SeaLevelM, Guid.NewGuid()), plate.Plates, spec, null)
	{
	}

	WorldSculptingGeneration(Ball ball, WorldSculptingState seed, Plate[] initialPlates, WorldSpec spec,
		IReadOnlyList<PlateRotation> rotations)
	{
		_ball = ball;
		var frozen = new WorldSpec();
		spec.CopyTo(frozen);
		// 粗层视图在会话构造时定一次，模块每轮只读，不保留跨轮气候状态。
		var climateCoarse = ball.Res > 2 ? CoarseLayer.Parent(ball, 2) : null;
		var plan = rotations == null ? BuildRotationPlan(initialPlates, frozen.Evolution) : new List<PlateRotation>(rotations).ToArray();
		float ridgeElevationM = frozen.Terrain.RidgeCrestDepthM * TerrainManager.HeightScale(frozen.Terrain);
		float oceanDepth = Math.Max(1f, seed.Surface.SeaLevelM - ridgeElevationM);
		var flexure = new PlateLoadFlexure(ball, frozen.Evolution);
		var stateModules = new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[]
			{
				new PlateMovementModule(plan, _ball, frozen.Evolution, rotations == null ? seed.Surface : null),
				new SculptingSurfaceTransportModule(_ball, oceanDepth, frozen.Evolution, accumulatePlateMotion: rotations == null),
				new PlateMechanicsModule(_ball, frozen.Evolution),
				new PlateTopologyModule(_ball),
				new SculptingTerrainModule(_ball, frozen.Terrain, flexure, frozen.Evolution),
				new WaterCycleSculptingModule(_ball, climateCoarse),
				new SculptingErosionModule(_ball, frozen.Terrain, frozen.Evolution.StepYears, flexure),
			};
		var composer = new Composer(_ball);
		var intermediateModules = new List<IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>>(stateModules)
		{
			new ClimateSculptingModule(_ball, frozen.Climate, frozen.Seed, climateCoarse, includeOceanProjection: false),
		};
		_statePipeline = new(intermediateModules, composer);
		var completeModules = new List<IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>>(stateModules)
			{
				new ClimateSculptingModule(_ball, frozen.Climate, frozen.Seed, climateCoarse),
				new HydrologySculptingModule(_ball),
				new BiomeSculptingModule(_ball),
				new Stage<IndexPipeline>("index", "query.index", HydrologySculptingModule.ModuleId,
					new[] { SculptingErosionModule.TerrainFact, HydrologySculptingModule.HydrologyFact }, (data, _) =>
					{
						var index = new IndexPipeline();
						index.Run(_ball, Terrain(data).Terrain,
							data.Read<HydrologySculptingModule.Result>(HydrologySculptingModule.ModuleId).Value.Rivers);
						return index;
					}),
			};
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(completeModules, composer);
		_session = new WorldSculptingSession<WorldSculptingState, WorldSculptingModuleOutput>(seed, pipeline);
	}

	internal Candidate PrepareNext(CancellationToken cancellation, Action<string> onModuleStarted = null)
	{
		var round = _session.PrepareNext(cancellation, onModuleStarted);
		var data = round.Data;
		var terrain = Terrain(data);
		var climate = data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId).Climate;
		var hydrology = data.Read<HydrologySculptingModule.Result>(HydrologySculptingModule.ModuleId).Value;
		var index = ReadStage<IndexPipeline>(data, "index");
		var facts = new WorldFacts(_ball, terrain.Plate, terrain.Terrain, climate, hydrology, index, null,
			terrain.Surface.SeaLevelM,
			biomeByCell: data.Read<BiomeSculptingModule.Result>(BiomeSculptingModule.ModuleId).Value,
			sculptingRoundIndex: round.Round.Index);
		cancellation.ThrowIfCancellationRequested();
		return new Candidate(round, new WorldGenSimulation.State(terrain.Plate, terrain.Terrain, climate, hydrology, index, facts));
	}

	internal void Commit(Candidate candidate) => _session.Commit(candidate.Round);

	/// <summary>推进不发布的中间轮，完整保留下一轮所需状态；需要地图时调用 PrepareNext 生成完整轮。</summary>
	internal void AdvanceState(CancellationToken cancellation, Action<string> onModuleStarted = null)
	{
		var round = _statePipeline.Prepare(_session.Current, checked(_session.CompletedRounds + 1), cancellation, onModuleStarted);
		_session.Commit(round);
	}

	internal static PlateRotation[] BuildRotationPlan(Plate[] plates, EvolutionSpec evolution)
	{
		// 种子的无量纲角速度按与洋底冷却、薄片松弛相同的构造步长换算。
		double radiansPerRound = PlateKinematics.RadiansPerOmegaStep(evolution);
		var plan = new PlateRotation[plates.Length];
		foreach (Plate plate in plates)
		{
			double x = plate.Omega.X, y = plate.Omega.Y, z = plate.Omega.Z;
			double magnitude = Math.Sqrt(x * x + y * y + z * z);
			var axis = magnitude == 0 ? new SpherePointD(0, 1, 0)
				: new SpherePointD(x / magnitude, y / magnitude, z / magnitude);
			plan[plate.PlateId] = new PlateRotation(plate.PlateId, axis, magnitude * radiansPerRound);
		}
		return plan;
	}

	static SculptingErosionModule.Result Terrain(SculptingData data)
		=> data.Read<SculptingErosionModule.Result>(SculptingErosionModule.ModuleId);

	static T ReadStage<T>(SculptingData data, string id) where T : class
		=> data.Read<Stage<T>.Result>(id).Value;

	internal sealed class Composer(Ball ball) : IWorldSculptingRoundComposer<WorldSculptingState, WorldSculptingModuleOutput>
	{
		public WorldSculptingState Compose(SculptingData data, CancellationToken cancellation)
		{
			var transport = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			var topology = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
			var source = data.Source;
			var surface = Terrain(data).Surface;
			long profile = WorldBuildProfile.Start();
			var elevations = SculptingElevationWriteback.Apply(ball, transport.SourceElevations, transport.Surface, surface,
				topology.Plates, transport.ContactOwners, transport.SampledCells, transport.MissingLocalElevations, cancellation,
				transport.RequiresElevationRebase);
			WorldBuildProfile.Mark(ref profile, "sculpting plate elevation writeback");
			var states = source.ModuleStates;
			foreach (string id in data.ReadableModuleIds)
				if (data.Read<WorldSculptingModuleOutput>(id) is IWorldSculptingStateUpdate update)
					states = update.ApplyTo(states);
			return new WorldSculptingState(source.WorldId, source.H3Resolution, source.Radius,
				topology.Plates, surface, elevations, states);
		}
	}

	// Adapter for existing domain stages with local inputs and a single typed result.
	sealed class Stage<T>(string id, string fact, string dependency, string[] required,
		Func<SculptingData, CancellationToken, T> run)
		: IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput> where T : class
	{
		internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, T value)
			: WorldSculptingModuleOutput(source, round)
		{
			internal T Value { get; } = value;
		}

		public string Id => id;
		public IReadOnlyCollection<string> Dependencies { get; } = Array.AsReadOnly(new[] { dependency });
		public IReadOnlyCollection<string> RequiredFacts { get; } = Array.AsReadOnly(required);
		public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { fact });

		public void Execute(SculptingData data, CancellationToken cancellation)
			=> data.Write(new Result(data.Source, data.Round, run(data, cancellation)));
	}
}
