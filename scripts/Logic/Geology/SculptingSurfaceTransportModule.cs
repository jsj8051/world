using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;
using SculptingData = World.Data.WorldSculptingRoundData<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Logic;

/// <summary>按本轮姿态反向采样旧地表，重建高程并处理张裂空缺。</summary>
internal sealed class SculptingSurfaceTransportModule(Ball ball, float newOceanDepthM, EvolutionSpec materialSpec = null,
	bool accumulatePlateMotion = false)
	: IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	readonly ContinentalCrustDynamics _crust = new(ball, materialSpec ?? new EvolutionSpec());
	readonly OceanCooling _cooling = new(materialSpec ?? new EvolutionSpec());

	internal const string ModuleId = "surface.transport";
	internal const string SurfaceFact = "surface.transported";
	internal const string ContactsFact = "surface.crust-contacts";
	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = Array.AsReadOnly(new[] { PlateMovementModule.ModuleId });
	public IReadOnlyCollection<string> RequiredFacts { get; } = Array.AsReadOnly(new[] { PlateMovementModule.PosesFact });
	public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { SurfaceFact, ContactsFact });

	internal sealed class Result(WorldSculptingState source, WorldSculptingRound round, SculptingSurfaceState surface,
		SculptingCrustContact[] contacts,
		IReadOnlyList<int> sampledCells, SculptingCoverage coverage, IReadOnlyList<int> contactOwners,
		PlateElevationState elevations, bool[] missingLocalElevations, bool requiresElevationRebase = false,
		OceanThermalState oceanThermal = null, PlateCoverageState plateCoverage = null, BasementReference basement = null)
		: WorldSculptingModuleOutput(source, round), IWorldSculptingStateUpdate
	{
		internal OceanThermalState OceanThermal { get; } = oceanThermal;
		public SculptingModuleStates ApplyTo(SculptingModuleStates states)
		{
			if (OceanThermal != null) states = states.With(OceanThermal);
			if (basement != null) states = states.With(basement);
			return plateCoverage == null ? states : states.With(plateCoverage);
		}
		internal SculptingSurfaceState Surface { get; } = surface;
		internal IReadOnlyList<SculptingCrustContact> Contacts { get; } = Array.AsReadOnly(contacts);
		internal IReadOnlyList<int> SampledCells { get; } = sampledCells;
		internal SculptingCoverage Coverage { get; } = coverage;
		internal IReadOnlyList<int> ContactOwners { get; } = contactOwners;
		internal PlateElevationState SourceElevations { get; } = elevations;
		internal IReadOnlyList<bool> MissingLocalElevations { get; } = Array.AsReadOnly(missingLocalElevations);
		internal bool RequiresElevationRebase { get; } = requiresElevationRebase;
	}

	public void Execute(SculptingData data, CancellationToken cancellation)
	{
		var source = data.Source;
		var previous = source.Surface;
		if (ball.Res != source.H3Resolution || ball.Radius != source.Radius
			|| !ball.CellIds.SequenceEqual(previous.CellIds))
			throw new ArgumentException("搬运网格与来源地表不一致", nameof(source));
		if (!float.IsFinite(newOceanDepthM) || newOceanDepthM <= 0)
			throw new ArgumentOutOfRangeException(nameof(newOceanDepthM));
		var movement = data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		var poses = movement.Plates.Select(plate => plate.Orientation).ToArray();
		int count = previous.CellCount;
		var contacts = new SculptingCrustContact[count];
		cancellation.ThrowIfCancellationRequested();
		bool stationary = poses.SequenceEqual(previous.SampledPlateOrientations) && movement.Deformation == null;
		var motion = new SculptingMotionSampler(ball, movement);
		var elevations = source.PlateElevations ?? PlateElevationState.FromSurface(previous, cancellation);
		long profile = WorldBuildProfile.Start();
		var discrete = accumulatePlateMotion && !stationary ? new PlateCoverageMotion(ball, movement) : null;
		var coverage = stationary ? null : SculptingCoverage.Build(ball, movement, cancellation, discrete);
		WorldBuildProfile.Mark(ref profile, "sculpting rotated coverage");
		var sampledCells = coverage == null ? Enumerable.Range(0, count).ToArray()
			: SculptingSurfaceSampling.Resolve(ball, coverage, contacts, cancellation);
		var columns = new SculptingSurfaceGaps.Columns(count);
		var missingLocalElevations = new bool[count];
		var sampler = new SculptingElevationSampler(ball, elevations);
		var advection = movement.Deformation?.HasLocalDeformation == true
			? new BasementAdvection(ball, source, data.Round.Index, cancellation) : null;
		var gaps = coverage == null ? null : SculptingSurfaceGaps.Classify(ball, columns, coverage, sampledCells,
			previous, contacts, newOceanDepthM, cancellation);
		long materialTiming = WorldBuildProfile.Start();
		var continentalCrust = _crust.Advance(movement, coverage, contacts, cancellation);
		WorldBuildProfile.Mark(ref materialTiming, "sculpting continental crust");
		var worldToPlate = new RotationD[poses.Length];
		var referenceWasLastSample = new bool[poses.Length];
		for (int plate = 0; plate < poses.Length; plate++)
		{
			RotationD reference = elevations.ReferencePose(plate);
			worldToPlate[plate] = RotationOps.Compose(reference, RotationOps.Inverse(
				movement.Deformation == null ? poses[plate] : previous.SampledPlateOrientations[plate]));
			referenceWasLastSample[plate] = ReferenceEquals(reference, previous.SampledPlateOrientations[plate]);
		}
		Parallel.For(0, count, new ParallelOptions { CancellationToken = cancellation }, cell =>
		{
			int sample = sampledCells[cell];
			if (sample < 0) return;
			int owner = previous.PlateOfCell[sample];
			columns.Owners[cell] = owner;
			var crust = previous.CrustTypes[sample];
			int origin = sample;
			if (discrete != null && crust == CrustType.Continental && owner != previous.PlateOfCell[cell])
			{
				int donor = continentalCrust.DominantSource(cell);
				if (donor >= 0 && previous.CrustTypes[donor] == crust) origin = donor;
			}
			int sourcePlate = previous.PlateOfCell[origin];
			columns.Heights[cell] = previous.BaseHeightM[origin];
			missingLocalElevations[cell] = sourcePlate != owner;
			if (!stationary)
			{
				Vector3 point = ball.CellDirs[cell];
				if (movement.Deformation != null) point = motion.Backtrack(sourcePlate, point);
				if (advection != null && advection.TrySample(cell, sourcePlate, crust, point, out float height))
					columns.Heights[cell] = height;
				else
				{
					var (x, y, z) = RotationOps.Apply(worldToPlate[sourcePlate], point.X, point.Y, point.Z);
					if (sampler.TrySample(sourcePlate, crust, new Vector3((float)x, (float)y, (float)z),
						referenceWasLastSample[sourcePlate] && discrete?.InverseSteps[sourcePlate] == null ? origin : -1, out height))
						columns.Heights[cell] = height;
					else missingLocalElevations[cell] = true;
				}
			}
			columns.CrustTypes[cell] = crust;
			columns.ProvinceIds[cell] = previous.CrustProvinceIds[sample];
		});

		if (coverage != null)
			SculptingSurfaceGaps.FillHeights(ball, columns, gaps, coverage, previous, newOceanDepthM, cancellation);

		var physicalHeights = continentalCrust.ProjectSurface(previous, columns, contacts, missingLocalElevations,
			newOceanDepthM, sampledCells);
		var oceanThermal = _cooling.Advance(source, sampledCells, columns.CrustTypes, physicalHeights, cancellation);

		var contactOwners = Array.AsReadOnly((int[])columns.Owners.Clone());
		var provinceTable = RebuildProvinces(previous, sampledCells, columns.Owners, columns.ProvinceIds);
		var surface = new SculptingSurfaceState(ball.Res, ball.CellIds, columns.Owners, physicalHeights, columns.CrustTypes,
			columns.ProvinceIds, provinceTable, poses, previous.SeaLevelM, columns.Heights, continentalCrust.Material);
		WorldBuildProfile.Mark(ref profile, "sculpting surface sampling");
		data.Write(new Result(source, data.Round, surface, contacts, Array.AsReadOnly(sampledCells),
			coverage, contactOwners, elevations, missingLocalElevations, movement.Deformation?.HasLocalDeformation == true,
			oceanThermal, discrete?.Next, advection?.Finish(data.Round.Index, columns, missingLocalElevations)));
	}

	static CrustProvince[] RebuildProvinces(SculptingSurfaceState previous, IReadOnlyList<int> samples,
		int[] owners, int[] provinceIds)
	{
		var result = previous.CrustProvinces.ToArray();
		var counts = new int[result.Length];
		var seeds = new int[result.Length];
		Array.Fill(seeds, -1);
		for (int cell = 0; cell < provinceIds.Length; cell++)
		{
			int province = provinceIds[cell];
			if (province < 0) continue;
			counts[province]++;
			if (seeds[province] < 0 || samples[cell] == result[province].SeedCell
				&& samples[seeds[province]] != result[province].SeedCell)
				seeds[province] = cell;
		}
		for (int province = 0; province < result.Length; province++)
		{
			CrustProvince old = result[province];
			int seed = seeds[province];
			result[province] = seed < 0
				? new CrustProvince(old.Id, old.Type, old.SeedCell, old.SeedPlateId, 0)
				: new CrustProvince(old.Id, old.Type, seed, owners[seed], counts[province]);
		}
		return result;
	}
}
