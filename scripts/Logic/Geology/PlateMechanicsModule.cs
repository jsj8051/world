using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>Computes stress, material damage and a fracture proposal without changing plate identities.</summary>
internal sealed class PlateMechanicsModule : IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "plate.mechanics";
	internal const string MechanicsFact = "plate.failure";
	readonly Ball _ball;
	readonly EvolutionSpec _material;
	PlateMechanicalMesh _mesh;
	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = new[] { PlateMovementModule.ModuleId, SculptingSurfaceTransportModule.ModuleId };
	public IReadOnlyCollection<string> RequiredFacts { get; } = new[] { PlateMovementModule.PosesFact, SculptingSurfaceTransportModule.SurfaceFact };
	public IReadOnlyCollection<string> ProducedFacts { get; } = new[] { MechanicsFact };
	internal PlateMechanicsModule(Ball ball, EvolutionSpec material)
	{
		_ball = ball; _material = new EvolutionSpec(); material.CopyTo(_material);
	}
	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, PlateDamageState damage,
		PlateRift.Proposal fracture, int nodeCount, int iterations, double residual)
		: WorldSculptingModuleOutput(source, round), IWorldSculptingStateUpdate
	{
		internal PlateDamageState Damage { get; } = damage;
		internal PlateRift.Proposal Fracture { get; } = fracture;
		internal int NodeCount { get; } = nodeCount;
		internal int Iterations { get; } = iterations;
		internal double RelativeResidual { get; } = residual;
		public SculptingModuleStates ApplyTo(SculptingModuleStates states) => states.With(Damage);
	}
	public void Execute(WorldSculptingRoundData<WorldSculptingState, WorldSculptingModuleOutput> data, CancellationToken cancellation)
	{
		long timing = WorldBuildProfile.Start();
		var transport = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var movement = data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		var damage = PlateMaterialFailure.Transport(data.Source.ModuleStates.Find<PlateDamageState>(), transport.SampledCells,
			transport.Coverage, transport.Contacts, cancellation);
		if (movement.Deformation == null && movement.Rotations.Select(PlateKinematics.TurnVector).Distinct().Take(2).Count() <= 1)
		{
			cancellation.ThrowIfCancellationRequested();
			data.Write(new Result(data.Source, data.Round, new PlateDamageState(damage), null, 0, 0, 0));
			return;
		}
		_mesh ??= PlateMechanicalMesh.For(_ball, cancellation);
		PlateStressSolver.Field field;
		if (movement.Deformation is { } deformation)
		{
			var turns = new Godot.Vector3[transport.Surface.CellCount];
			for (int cell = 0; cell < turns.Length; cell++)
			{
				int sample = transport.SampledCells[cell];
				turns[cell] = sample >= 0 ? deformation.NodeTurns[deformation.NodeOfCell[sample]]
					: PlateKinematics.TurnVector(movement.Rotations[transport.Surface.PlateOfCell[cell]]);
			}
			field = new PlateStressSolver(_mesh).RecoverMotion(transport.Surface.PlateOfCell, turns, cancellation);
		}
		else
		{
			var loads = PlateBoundaryLoading.Build(_mesh, transport.Surface.PlateOfCell, movement.Rotations, cancellation);
			if (loads.All(load => load == Godot.Vector3.Zero))
			{
				cancellation.ThrowIfCancellationRequested();
				data.Write(new Result(data.Source, data.Round, new PlateDamageState(damage), null, 0, 0, 0));
				return;
			}
			var rigidity = PlateMaterialFailure.Rigidity(transport.Surface, _material, damage);
			field = new PlateStressSolver(_mesh).Solve(transport.Surface.PlateOfCell, rigidity, loads, cancellation);
		}
		WorldBuildProfile.Mark(ref timing, "sculpting plate stress");
		PlateMaterialFailure.Accumulate(damage, field, cancellation);
		var fracture = new PlateRift(_mesh).Find(transport.Surface.PlateOfCell, field, damage, cancellation);
		WorldBuildProfile.Mark(ref timing, "sculpting fracture planning");
		data.Write(new Result(data.Source, data.Round, new PlateDamageState(damage), fracture,
			field.Response.Length, field.Iterations, field.RelativeResidual));
	}
}
