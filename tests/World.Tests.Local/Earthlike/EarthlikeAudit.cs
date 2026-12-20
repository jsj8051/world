using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

internal static class EarthlikeAudit
{
	internal static void Run(int resolution, int seed, string path, string cellsPath = null)
	{
		var spec = new WorldSpec { Seed = seed, Layout = ContinentLayout.Earthlike };
		var simulation = new WorldGenSimulation(resolution, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var ball = simulation.Ball;
		var generation = new WorldSculptingGeneration(ball, plate, terrain, spec);
		var initial = WorldSculptingStateFactory.FromSurface(ball, plate.Plates, plate.PlateOfCell,
			plate.Crust, terrain.HeightM, spec.Terrain.SeaLevelM, Guid.NewGuid()).Surface;
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		hash.AppendData(MemoryMarshal.AsBytes(terrain.HeightM.AsSpan()));
		hash.AppendData(MemoryMarshal.AsBytes(plate.PlateOfCell.AsSpan()));
		string fingerprint = Convert.ToHexString(hash.GetHashAndReset());
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		double totalArea = areas.Sum();
		double volume = areas.Where((_, i) => initial.CrustTypes[i] == CrustType.Continental).Sum()
			* spec.Evolution.InitialContinentalThicknessKm;
		var regions = new TerrainRegions(ball, areas);
		var tracker = new MountainBeltTracker(ball, areas, spec.Evolution);
		var continuity = new SurfaceContinuity(ball, initial, areas);
		var samples = new List<object>();
		samples.Add(new { Round = 0, Terrain = regions.Measure(initial) });
		var watch = Stopwatch.StartNew();
		double emergence = 0, flooding = 0, maxError = 0, initialWater = 0, maxWaterError = 0;
		long collision = 0, extension = 0, ridge = 0, subduction = 0, newOcean = 0;
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		for (int round = 1; round <= 100; round++)
		{
			var candidate = generation.PrepareNext(default);
			generation.Commit(candidate);
			var state = candidate.Round.Candidate;
			var surface = state.Surface;
			var motion = candidate.Round.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
			continuity.Advance(motion);
			var tectonics = candidate.Round.Data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId).Plate;
			var transport = candidate.Round.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			double dry = 0, solid = 0, load = 0, erosion = 0;
			for (int i = 0; i < areas.Length; i++)
			{
				var column = surface.ContinentalCrust[i];
				solid += column.SolidVolumeKm3;
				load += column.SurfaceLoadKm3;
				erosion += column.ErodedBedrockKm3;
				bool land = surface.HeightM[i] > surface.SeaLevelM;
				bool wasLand = motion.Source.Surface.HeightM[i] > motion.Source.Surface.SeaLevelM;
				if (land) dry += areas[i];
				if (land && !wasLand) emergence += areas[i];
				if (!land && wasLand) flooding += areas[i];
				if (transport.Contacts[i] == SculptingCrustContact.OceanSpreading) newOcean++;
			}
			for (int e = 0; e < tectonics.Boundaries.Edges.Length; e++)
			{
				var edge = tectonics.Boundaries.Edges[e];
				bool a = surface.CrustTypes[edge.CellA] == CrustType.Continental;
				bool b = surface.CrustTypes[edge.CellB] == CrustType.Continental;
				var kind = tectonics.Boundary.EdgeKind[e];
				if (kind == BoundaryKind.Convergent)
				{
					if (a && b) collision++;
					else subduction++;
				}
				if (kind == BoundaryKind.Divergent)
				{
					if (a && b) extension++;
					if (!a && !b) ridge++;
				}
			}
			double accreted = state.ModuleStates.Find<ArcAccretionState>()?.TotalKm3 ?? 0;
			double water = state.ModuleStates.Find<PlanetWaterState>().TotalKm3;
			if (round == 1) initialWater = water;
			maxWaterError = Math.Max(maxWaterError, Math.Abs(water - initialWater) / Math.Max(1, initialWater));
			if (!double.IsFinite(maxWaterError) || maxWaterError > 1e-9)
				throw new InvalidOperationException($"第 {round} 轮水量相对误差 {maxWaterError}");
			maxError = Math.Max(maxError, Math.Abs(solid / (volume + accreted) - 1));
			if (!double.IsFinite(maxError) || maxError > 1e-9 || Math.Abs(load) > volume * 1e-10
				|| accreted > spec.Evolution.InitialMantleVolumeKm3 || surface.HeightM.Any(h => !float.IsFinite(h)))
				throw new InvalidOperationException($"第 {round} 轮材料收支或高程异常");
			if (round % 10 == 0 || round == 1)
				Console.WriteLine($"{seed} res{resolution} {round} {watch.Elapsed.TotalSeconds:F1}s land={dry / totalArea:P2} peak={surface.HeightM.Max() - surface.SeaLevelM:F1}m");
			if (round is not (1 or 25 or 50 or 75 or 98 or 99 or 100)) continue;
			var mountains = tracker.Measure(surface, motion);
			samples.Add(new { Round = round, Terrain = regions.Measure(surface), Mountains = mountains,
				Continuity = continuity.Measure(surface),
				MaximumHeightM = surface.HeightM.Max() - surface.SeaLevelM, ErodedKm3 = erosion,
				AccretionKm3 = accreted, MaxRelativeSolidError = maxError, MaxRelativeWaterError = maxWaterError,
				CumulativeEmergenceKm2 = emergence, CumulativeFloodingKm2 = flooding,
				ContinentalClosingEdgeRounds = collision, ContinentalOpeningEdgeRounds = extension,
				OceanOpeningEdgeRounds = ridge, SubductionEdgeRounds = subduction, NewOceanCellRounds = newOcean });
			var report = new { Seed = seed, Resolution = resolution, InitialFingerprint = fingerprint,
				CompletedRounds = round, LandInRange = round == 100 && dry / totalArea is >= .25 and <= .35,
				PersistentBelt = round == 100 && tracker.Persistent, Samples = samples };
			File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
			if (round == 100 && cellsPath != null) WriteHeightComparison(initial, surface, cellsPath);
		}
	}

	static void WriteHeightComparison(SculptingSurfaceState initial, SculptingSurfaceState final, string path)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		using var writer = new StreamWriter(path);
		writer.WriteLine("cell_id,initial_m,final_m");
		for (int i = 0; i < initial.CellCount; i++)
			writer.WriteLine(FormattableString.Invariant(
				$"{initial.CellIds[i]:x},{initial.HeightM[i] - initial.SeaLevelM:R},{final.HeightM[i] - final.SeaLevelM:R}"));
	}
}
