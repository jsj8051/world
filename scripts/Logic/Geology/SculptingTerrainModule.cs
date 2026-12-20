using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>将本轮相对位移作用在已搬运地表上，重建海陆和构造事实。</summary>
internal sealed class SculptingTerrainModule(Ball ball, TerrainSpec spec,
	PlateLoadFlexure flexure, EvolutionSpec material = null)
	: IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	readonly double _radiansPerOmegaStep = material == null ? 1 : PlateKinematics.RadiansPerOmegaStep(material);
	readonly double _motionPerRadian = material == null ? 0 : SphericalFbmNoise.WorldRadiusKm
		* PlateBoundaryOps.ActiveMotion / (material.ActiveSpeedKmPerMa * (material.StepYears / 1e6));
	internal SculptingTerrainModule(Ball ball, TerrainSpec spec) : this(ball, spec, new PlateLoadFlexure(ball, new EvolutionSpec())) { }

	internal const string ModuleId = "terrain";
	internal const string TerrainFact = "terrain.sculpted";
	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = Array.AsReadOnly(new[]
		{ PlateMovementModule.ModuleId, SculptingSurfaceTransportModule.ModuleId, PlateTopologyModule.ModuleId });
	public IReadOnlyCollection<string> RequiredFacts { get; } = Array.AsReadOnly(new[]
		{ SculptingSurfaceTransportModule.SurfaceFact, SculptingSurfaceTransportModule.ContactsFact,
			PlateTopologyModule.TerritoriesFact, PlateMovementModule.PosesFact });
	public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { TerrainFact });

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round,
		SculptingSurfaceState surface, PlatePipeline plate, TerrainPipeline terrain, double addedKm3)
		: WorldSculptingModuleOutput(source, round), IWorldSculptingStateUpdate
	{
		internal double AddedKm3 { get; } = addedKm3;
		public SculptingModuleStates ApplyTo(SculptingModuleStates states) => AddedKm3 == 0 ? states
			: states.With(new ArcAccretionState((states.Find<ArcAccretionState>()?.TotalKm3 ?? 0) + AddedKm3));
		internal SculptingSurfaceState Surface { get; } = surface;
		internal PlatePipeline Plate { get; } = plate;
		internal TerrainPipeline Terrain { get; } = terrain;
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		long timing = WorldBuildProfile.Start();
		var movement = data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		var transport = data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var topology = data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
		var surface = topology.Surface;
		int[] owners = surface.PlateOfCell.ToArray();
		var crust = new CrustField(surface.CrustTypes.ToArray(), surface.CrustProvinceIds.ToArray(),
			surface.CrustProvinces.ToArray());
		var plates = new Plate[topology.Plates.Count];
		for (int id = 0; id < plates.Length; id++)
		{
			var plate = topology.Plates[id];
			var direction = RotationOps.Apply(plate.Orientation, plate.ReferenceSeed);
			var rotation = plate.RotationOverride ?? movement.Rotations[id];
			double angularSpeed = plate.IsExtinct ? 0 : Math.IEEERemainder(rotation.AngleRadians, 2 * Math.PI) / _radiansPerOmegaStep;
			plates[id] = new Plate
			{
				PlateId = id,
				Density = (float)plate.Density,
				SeedTheta = (float)Math.Acos(Math.Clamp(direction.Y, -1, 1)),
				SeedPhi = (float)Math.Atan2(direction.Z, direction.X),
				Omega = new Godot.Vector3((float)(rotation.Axis.X * angularSpeed), (float)(rotation.Axis.Y * angularSpeed),
					(float)(rotation.Axis.Z * angularSpeed)),
			};
		}

		cancellation.ThrowIfCancellationRequested();
		var boundaries = PlateBoundaryBuilder.Build(ball, owners, plates);
		var motion = new SculptingMotionSampler(ball, movement);
		var boundary = PlateBoundaryFields.Build(ball, boundaries, crust, plates,
			edge => Measure(edge, motion, transport.ContactOwners), transport.OceanThermal);
		var tectonic = TectonicInfluenceOps.Build(ball, boundaries, plates, crust, owners, boundary.EdgeMotion,
			TectonicInfluenceOps.WorldSearchRadiusKm, boundary);
		double consumed = data.Source.ModuleStates.Find<ArcAccretionState>()?.TotalKm3 ?? 0;
		surface = ArcAccretion.Accrete(ball, surface, boundaries, boundary, material, Math.Max(0, spec.MountainArcInlandKm),
			(material?.InitialMantleVolumeKm3 ?? 0) - consumed, out double addedKm3, cancellation);
		float[] heights = surface.HeightM.ToArray();
		var transient = SculptingRelief.Apply(ball, spec, heights, transport, boundaries, boundary,
			material?.ActiveSpeedKmPerMa, cancellation);
		transient = flexure.Apply(surface, heights, transient, cancellation);

		var platePipeline = new PlatePipeline();
		platePipeline.SetSurface(new WorldSurfaceInput(owners, plates, crust, heights, boundaries, boundary));
		var terrainPipeline = new TerrainPipeline();
		terrainPipeline.SetSurface(ball, heights, surface.SeaLevelM, tectonic);
		data.Write(new Result(data.Source, data.Round, surface.WithHeights(heights, transient), platePipeline, terrainPipeline, addedKm3));
		WorldBuildProfile.Mark(ref timing, "sculpting terrain");
	}

	float Measure(PlateBoundaryEdge edge, SculptingMotionSampler motion, IReadOnlyList<int> contactOwners)
	{
		int plateA = contactOwners[edge.CellA], plateB = contactOwners[edge.CellB];
		if (plateA == plateB) return 0;
		float widths = SculptingBoundaryMotion.NormalMotion(ball, edge.CellA, edge.CellB, plateA, plateB, motion);
		// 与 PlateBoundaryFields.FromEvolution 同尺度。显式无时间单位的几何调用保留格宽。
		if (_motionPerRadian == 0) return widths;
		double chord = ball.CellDirs[edge.CellA].DistanceTo(ball.CellDirs[edge.CellB]);
		return (float)(widths * chord * _motionPerRadian);
	}

}
