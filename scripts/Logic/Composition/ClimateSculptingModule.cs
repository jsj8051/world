using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>每轮从当轮地形生成温度、风和降雨倾向的独立模块；逐月是季节剖面，不是时间推进。</summary>
internal sealed class ClimateSculptingModule : IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "climate";
	internal const string ForcingFact = "climate.forcing";

	readonly Ball _ball;
	readonly ClimateSpec _spec;
	readonly int _seed;
	readonly CoarseLayer _coarseLayer;
	readonly bool _includeOceanProjection;
	DiagnosticWindModel.StaticGeometry _windGeometry;

	internal ClimateSculptingModule(Ball ball, ClimateSpec spec, int seed, CoarseLayer coarseLayer = null,
		bool includeOceanProjection = true)
	{
		_ball = ball ?? throw new ArgumentNullException(nameof(ball));
		_spec = spec ?? throw new ArgumentNullException(nameof(spec));
		_seed = seed;
		_coarseLayer = coarseLayer;
		_includeOceanProjection = includeOceanProjection;
	}

	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = Array.AsReadOnly(new[] { SculptingTerrainModule.ModuleId });
	public IReadOnlyCollection<string> RequiredFacts { get; } = Array.AsReadOnly(new[] { SculptingTerrainModule.TerrainFact });
	public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { ForcingFact });

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, ClimatePipeline value)
		: WorldSculptingModuleOutput(source, round)
	{
		internal ClimatePipeline Value { get; } = value ?? throw new ArgumentNullException(nameof(value));
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		var terrain = data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId);
		_windGeometry ??= DiagnosticWindModel.BuildStaticGeometry(_ball.CellDirs, _ball.CellNeighbors,
			SpatialScale.Of(_ball).NeighborCenterKm, cancellation);
		var climate = new ClimatePipeline();
		if (_includeOceanProjection)
			climate.Run(_ball, terrain.Terrain, terrain.Surface.SeaLevelM, _spec, _seed, cancellation, _coarseLayer, _windGeometry);
		else
			climate.RunForcing(_ball, terrain.Terrain, terrain.Surface.SeaLevelM, _spec, _seed, cancellation, _coarseLayer, _windGeometry);
		data.Write(new Result(data.Source, data.Round, climate));
	}
}
