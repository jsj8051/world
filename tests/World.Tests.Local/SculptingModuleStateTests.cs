using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.Logic;
using World.Utils;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Tests;

internal static class SculptingModuleStateTests
{
	sealed record Counter(int Value);
	sealed record Retained(int Value);

	internal static void ContributionsCommitWithoutComposerChanges()
	{
		var sim = new WorldGenSimulation(1, 2);
		var spec = new WorldSpec();
		var (plate, terrain) = sim.PrepareInitialSurface(spec, default);
		var seed = WorldSculptingStateFactory.FromSurface(sim.Ball, plate.Plates, plate.PlateOfCell,
			plate.Crust, terrain.HeightM, 0, Guid.NewGuid());
		var states = SculptingModuleStates.Empty.With(new Retained(29));
		var source = new WorldSculptingState(seed.WorldId, seed.H3Resolution, seed.Radius,
			seed.Plates, seed.Surface, seed.PlateElevations, states);
		var pipeline = new WorldSculptingPipeline<WorldSculptingState, WorldSculptingModuleOutput>(
			new IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>[]
			{
				new PlateMovementModule(WorldSculptingGeneration.BuildRotationPlan(plate.Plates, spec.Evolution)),
				new SculptingSurfaceTransportModule(sim.Ball, 1500),
				new PlateMechanicsModule(sim.Ball, spec.Evolution), new PlateTopologyModule(sim.Ball),
				new SculptingTerrainModule(sim.Ball, spec.Terrain),
				new ClimateSculptingModule(sim.Ball, spec.Climate, spec.Seed), new WaterCycleSculptingModule(sim.Ball),
				new SculptingErosionModule(sim.Ball, spec.Terrain, spec.Evolution.StepYears,
					new PlateLoadFlexure(sim.Ball, spec.Evolution)), new Contribution(),
			}, new WorldSculptingGeneration.Composer(sim.Ball));
		var first = pipeline.Prepare(source, 1).Candidate;
		var retry = pipeline.Prepare(source, 1).Candidate;
		var second = pipeline.Prepare(first, 2).Candidate;
		Program.True(source.ModuleStates.Find<Counter>() == null
			&& first.ModuleStates.Find<Counter>().Value == 1
			&& retry.ModuleStates.Find<Counter>().Value == 1
			&& second.ModuleStates.Find<Counter>().Value == 2,
			"合并器自动提交新模块状态，重试保持来源冻结");
		Program.True(ReferenceEquals(first.ModuleStates.Find<Retained>(), source.ModuleStates.Find<Retained>()),
			"模块提交保留其他所有者的状态");
	}

	sealed class Contribution : IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
	{
		public string Id => "counter";
		public IReadOnlyCollection<string> Dependencies { get; } = new[] { SculptingTerrainModule.ModuleId };
		public IReadOnlyCollection<string> RequiredFacts { get; } = new[] { SculptingTerrainModule.TerrainFact };
		public IReadOnlyCollection<string> ProducedFacts { get; } = new[] { "counter.updated" };

		public void Execute(SculptingData data, CancellationToken cancellation)
			=> data.Write(new Output(data.Source, data.Round));

		sealed class Output(WorldSculptingState source, WorldSculptingRound round)
			: WorldSculptingModuleOutput(source, round), IWorldSculptingStateUpdate
		{
			public SculptingModuleStates ApplyTo(SculptingModuleStates states)
				=> states.With(new Counter((Source.ModuleStates.Find<Counter>()?.Value ?? 0) + 1));
		}
	}
}
