using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>Publishes final plate identities after merging, fracture acceptance and detached-fragment resolution.</summary>
internal sealed class PlateTopologyModule(Ball ball) : IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	internal const string ModuleId = "plate.topology";
	internal const string TerritoriesFact = "plate.territories";
	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = new[]
		{ PlateMovementModule.ModuleId, SculptingSurfaceTransportModule.ModuleId, PlateMechanicsModule.ModuleId };
	public IReadOnlyCollection<string> RequiredFacts { get; } = new[]
		{ SculptingSurfaceTransportModule.SurfaceFact, PlateMechanicsModule.MechanicsFact };
	public IReadOnlyCollection<string> ProducedFacts { get; } = new[] { TerritoriesFact };
	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, SculptingSurfaceState surface,
		IReadOnlyList<SculptingPlateState> plates, int? fracturedParent)
		: WorldSculptingModuleOutput(source, round)
	{
		internal SculptingSurfaceState Surface { get; } = surface;
		internal IReadOnlyList<SculptingPlateState> Plates { get; } = plates;
		internal int? FracturedParent { get; } = fracturedParent;
	}

	public void Execute(WorldSculptingRoundData<WorldSculptingState, WorldSculptingModuleOutput> data, CancellationToken cancellation)
	{
		long timing = WorldBuildProfile.Start();
		var movement = data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		var transport = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var failure = data.Read<PlateMechanicsModule.Result>(PlateMechanicsModule.ModuleId);
		var owners = transport.Surface.PlateOfCell.ToArray();
		var plates = SculptingPlateTopology.Update(ball, movement, owners, transport.Coverage, cancellation).ToList();
		int? fractured = null;
		if (failure.Fracture is { } proposal && CanApply(proposal, owners, transport.Surface.PlateOfCell, plates))
		{
			ApplyFracture(proposal, owners, plates, movement.Rotations);
			fractured = proposal.ParentId;
		}
		PlateFragmentAccretion.Apply(ball, owners, plates, movement.Rotations, cancellation);
		var surface = transport.Surface.WithTopology(owners, plates);
		WorldBuildProfile.Mark(ref timing, "sculpting plate topology");
		data.Write(new Result(data.Source, data.Round, surface, plates.AsReadOnly(), fractured));
	}

	static bool CanApply(PlateRift.Proposal proposal, int[] owners, IReadOnlyList<int> former,
		List<SculptingPlateState> plates)
	{
		if (plates[proposal.ParentId].IsExtinct) return false;
		for (int cell = 0; cell < owners.Length; cell++)
			if ((former[cell] == proposal.ParentId || owners[cell] == proposal.ParentId) && former[cell] != owners[cell]) return false;
		return true;
	}

	void ApplyFracture(PlateRift.Proposal proposal, int[] owners, List<SculptingPlateState> plates,
		IReadOnlyList<PlateRotation> rotations)
	{
		int parent = proposal.ParentId, child = plates.Count;
		var plate = plates[parent];
		var motion = PlateKinematics.TurnVector(plate.RotationOverride ?? rotations[parent]);
		var division = proposal.Division;
		// Apply one common scale, preserving the area-weighted mean rotation of the original plate.
		float maximum = Math.Max(division.ParentResponse.Length(), division.ChildResponse.Length());
		float scale = PlateFragmentMotion.ReleaseScale(motion, maximum, rotations);
		var parentCenter = Vector3.Zero; var childCenter = Vector3.Zero;
		for (int cell = 0; cell < owners.Length; cell++)
		{
			if (owners[cell] != parent) continue;
			if (division.ChildCells.Contains(cell)) { owners[cell] = child; childCenter += ball.CellDirs[cell]; }
			else parentCenter += ball.CellDirs[cell];
		}
		var parentSeed = PlateFragmentMotion.ReferenceSeed(parentCenter, plate);
		var childSeed = PlateFragmentMotion.ReferenceSeed(childCenter, plate);
		plates[parent] = plate.WithFragmentMotion(parentSeed, PlateKinematics.Rotation(parent, motion + division.ParentResponse * scale));
		plates.Add(new SculptingPlateState(child, plate.Density, childSeed, plate.Orientation)
			.WithFragmentMotion(childSeed, PlateKinematics.Rotation(child, motion + division.ChildResponse * scale)));
	}
}
