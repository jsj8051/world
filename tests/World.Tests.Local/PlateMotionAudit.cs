using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

/// <summary>Records area, coast-length width proxies and crust budgets for identical initial worlds over long runs.</summary>
internal static class PlateMotionAudit
{
	readonly record struct MotionMetrics(double RelativeRmsKm, double? LandMedianKm,
		double DrivenClosingKm2, double ResolvedClosingKm2, double DrivenOpeningKm2, double ResolvedOpeningKm2,
		double InteriorShorteningKm2, double InteriorExtensionKm2,
		double DrivenClosingLengthKm, double ClosingOnDrivenEdgesKm2);

	internal static void Run(int resolution, int rounds, int seed, string output, int? trackedPlate = null,
		int minimumBoundaryHops = 0, bool traceOrogeny = false)
	{
		var spec = new WorldSpec { Seed = seed, Layout = ContinentLayout.Earthlike };
		var simulation = new WorldGenSimulation(resolution, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var ball = simulation.Ball;
		var generation = new WorldSculptingGeneration(ball, plate, terrain, spec);
		var areas = Array.ConvertAll(ball.CellIds, SpatialScale.ExactCellAreaKm2);
		var orogeny = traceOrogeny ? new OrogenyAudit(ball, spec, areas) : null;
		using var initialHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		initialHash.AppendData(MemoryMarshal.AsBytes(terrain.HeightM.AsSpan()));
		initialHash.AppendData(MemoryMarshal.AsBytes(plate.PlateOfCell.AsSpan()));
		string initialFingerprint = Convert.ToHexString(initialHash.GetHashAndReset());
		var initial = WorldSculptingStateFactory.FromSurface(ball, plate.Plates, plate.PlateOfCell,
			plate.Crust, terrain.HeightM, spec.Terrain.SeaLevelM, Guid.NewGuid()).Surface;
		double initialVolume = Enumerable.Range(0, areas.Length).Where(i => initial.CrustTypes[i] == CrustType.Continental)
			.Sum(i => areas[i] * spec.Evolution.InitialContinentalThicknessKm);
		var tracker = trackedPlate.HasValue
			? new PlateSubsidenceAudit(ball, spec.Evolution, initial, areas, trackedPlate.Value, minimumBoundaryHops) : null;
		double accreted = 0;
		var samples = new List<object> { Measure(initial, 0, 0) };
		var watch = Stopwatch.StartNew();
		for (int round = 1; round <= rounds; round++)
		{
			var candidate = generation.PrepareNext(default); generation.Commit(candidate);
			var surface = candidate.Round.Candidate.Surface;
			accreted = candidate.Round.Candidate.ModuleStates.Find<ArcAccretionState>()?.TotalKm3 ?? 0;
			double ratio = surface.ContinentalCrust.Sum(column => column.SolidVolumeKm3) / (initialVolume + accreted);
			double netLoad = surface.ContinentalCrust.Sum(column => column.SurfaceLoadKm3);
			if (Math.Abs(netLoad) > 1e-10 * initialVolume)
				throw new InvalidOperationException($"Round {round}: erosion and sediment budgets disagree.");
			if (Math.Abs(ratio - 1) > 1e-9 || surface.HeightM.Any(height => !float.IsFinite(height)))
				throw new InvalidOperationException($"Round {round}: crust budget or finite-height invariant failed.");
			var motion = candidate.Round.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
			tracker?.Advance(motion, surface);
			if (traceOrogeny || round == 1 || round % 10 == 0 || round == rounds)
			{
				var budget = orogeny?.Measure(candidate.Round);
				var sample = Measure(surface, round, watch.Elapsed.TotalSeconds, motion, budget); samples.Add(sample);
				Console.WriteLine(JsonSerializer.Serialize(sample));
				Save();
			}
			if (round == rounds)
			{
				using var cells = new StreamWriter(Path.ChangeExtension(output, "cells.csv"));
				cells.WriteLine("cell_id,height_m,crust_type,plate_id");
				for (int cell = 0; cell < areas.Length; cell++) cells.WriteLine(string.Join(",",
					ball.CellIds[cell].ToString("x"), surface.HeightM[cell].ToString("R", CultureInfo.InvariantCulture),
					(int)surface.CrustTypes[cell], surface.PlateOfCell[cell]));
			}
		}
		Save();

		void Save()
		{
			Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
			File.WriteAllText(output, JsonSerializer.Serialize(new { Resolution = resolution, Seed = seed, Rounds = rounds,
				InitialFingerprint = initialFingerprint, TrackedInitialPlate = trackedPlate, MinimumBoundaryHops = minimumBoundaryHops,
				Samples = samples, PeakWorkingSetBytes = Process.GetCurrentProcess().PeakWorkingSet64 },
				new JsonSerializerOptions { WriteIndented = true }));
		}

		MotionMetrics MeasureMotion(PlateMovementResult motion)
		{
			var source = motion.Source.Surface;
			var turns = motion.Rotations.Select(PlateKinematics.TurnVector).ToArray();
			var driving = motion.Plates.Select((plate, id) => plate.DrivingRotation == null
				? turns[id] : PlateKinematics.TurnVector(plate.DrivingRotation)).ToArray();
			Godot.Vector3 Turn(int cell) => motion.Deformation is { } field
				? field.NodeTurns[field.NodeOfCell[cell]] : turns[source.PlateOfCell[cell]];
			var landSteps = new List<double>();
			var interiorShortening = new double[areas.Length];
			double drivenClosing = 0, resolvedClosing = 0, drivenOpening = 0, resolvedOpening = 0;
			double drivenLength = 0, closingOnDrivenEdges = 0;
			double sum = 0, length = 0;
			for (int i = 0; i < areas.Length; i++)
			{
				if (source.HeightM[i] > source.SeaLevelM) landSteps.Add(6371 * Turn(i).Cross(ball.CellDirs[i]).Length());
				foreach (int j in ball.CellNeighbors[i])
				{
					int a = source.PlateOfCell[i], b = source.PlateOfCell[j];
					if (j <= i) continue;
					bool continental = source.CrustTypes[i] == CrustType.Continental && source.CrustTypes[j] == CrustType.Continental;
					if (a == b && (!continental || motion.Deformation == null)) continue;
					var midpoint = (ball.CellDirs[i] + ball.CellDirs[j]).Normalized();
					double edge = (areas[i] + areas[j]) / (3 * 6371 * ball.CellDirs[i].DistanceTo(ball.CellDirs[j]));
					var relative = (Turn(i) - Turn(j)).Cross(midpoint);
					if (a != b)
					{
						sum += edge * relative.LengthSquared();
						length += edge;
					}
					if (!continental) continue;
					var normal = (ball.CellDirs[j] - ball.CellDirs[i]).Normalized();
					double resolved = 6371 * edge * relative.Dot(normal);
					if (a == b)
					{
						// 同板陆壳共享边两侧各分一半，先在格内抵消不同方向的伸缩，再按正负汇总。
						interiorShortening[i] += .5 * resolved;
						interiorShortening[j] += .5 * resolved;
						continue;
					}
					double driven = 6371 * edge * (driving[a] - driving[b]).Cross(midpoint).Dot(normal);
					if (driven > 0)
					{
						drivenLength += edge;
						closingOnDrivenEdges += Math.Max(0, resolved);
					}
					drivenClosing += Math.Max(0, driven);
					drivenOpening += Math.Max(0, -driven);
					resolvedClosing += Math.Max(0, resolved);
					resolvedOpening += Math.Max(0, -resolved);
				}
			}
			landSteps.Sort();
			return new MotionMetrics(length > 0 ? 6371 * Math.Sqrt(sum / length) : 0,
				landSteps.Count == 0 ? null : landSteps[landSteps.Count / 2],
				drivenClosing, resolvedClosing, drivenOpening, resolvedOpening,
				interiorShortening.Sum(value => Math.Max(0, value)), interiorShortening.Sum(value => Math.Max(0, -value)),
				drivenLength, closingOnDrivenEdges);
		}

		object Measure(SculptingSurfaceState surface, int round, double seconds, PlateMovementResult motion = null,
			OrogenyAudit.Budget orogenyBudget = null)
		{
			int n = areas.Length; var land = new bool[n]; var continent = new bool[n];
			double landArea = 0, lowArea = 0, highArea = 0, continentArea = 0, landCoast = 0, continentalMargin = 0;
			double footprint = 0, thickened = 0, thinned = 0, submerged = 0, oceanLand = 0;
			double landLost = 0, landGained = 0, changedOwner = 0, retainedLand = 0, elevationChange = 0;
			var heights = new List<(float Height, double Area)>();
			for (int cell = 0; cell < n; cell++)
			{
				land[cell] = surface.HeightM[cell] > surface.SeaLevelM;
				bool initiallyLand = initial.HeightM[cell] > initial.SeaLevelM;
				if (initial.PlateOfCell[cell] != surface.PlateOfCell[cell]) changedOwner += areas[cell];
				if (initiallyLand && !land[cell]) landLost += areas[cell];
				if (!initiallyLand && land[cell]) landGained += areas[cell];
				if (initiallyLand && land[cell])
				{
					retainedLand += areas[cell];
					elevationChange += areas[cell] * Math.Abs(surface.HeightM[cell] - initial.HeightM[cell]);
				}
				continent[cell] = surface.CrustTypes[cell] == CrustType.Continental;
				if (continent[cell]) continentArea += areas[cell];
				if (continent[cell] && !land[cell]) submerged += areas[cell];
				if (!continent[cell] && land[cell]) oceanLand += areas[cell];
				if (surface.ContinentalCrust != null)
				{
					var material = surface.ContinentalCrust[cell];
					double anomaly = material.VolumeKm3 / spec.Evolution.InitialContinentalThicknessKm - material.AreaKm2;
					footprint += material.AreaKm2;
					thickened += Math.Max(0, anomaly);
					thinned += Math.Max(0, -anomaly);
				}
				if (!land[cell]) continue;
				landArea += areas[cell]; heights.Add((surface.HeightM[cell], areas[cell]));
				if (surface.HeightM[cell] < surface.SeaLevelM + 900) lowArea += areas[cell];
				if (surface.HeightM[cell] >= surface.SeaLevelM + 1800) highArea += areas[cell];
			}
			for (int cell = 0; cell < n; cell++)
			foreach (int other in ball.CellNeighbors[cell])
			{
				if (other <= cell || land[cell] == land[other] && continent[cell] == continent[other]) continue;
				double distance = ball.CellDirs[cell].DistanceTo(ball.CellDirs[other]) * 6371;
				double length = (areas[cell] + areas[other]) / (3 * distance);
				if (land[cell] != land[other]) landCoast += length;
				if (continent[cell] != continent[other]) continentalMargin += length;
			}
			heights.Sort((a,b) => a.Height.CompareTo(b.Height));
			double accumulated = 0; float median = 0;
			foreach (var item in heights) { accumulated += item.Area; if (accumulated >= .5 * landArea) { median = item.Height; break; } }
			MotionMetrics? step = motion == null ? null : MeasureMotion(motion);
			return new { Round = round, Seconds = seconds, LandAreaKm2 = landArea, Subsidence = tracker?.Measure(surface),
				TectonicTimeMa = round * (spec.Evolution.StepYears / 1e6),
				SubmergedInitialLandKm2 = landLost, EmergedLandKm2 = landGained,
				ChangedPlateOwnerKm2 = changedOwner,
				RetainedLandMeanAbsoluteHeightChangeM = retainedLand > 0 ? elevationChange / retainedLand : (double?)null,
				ContinentalFootprintKm2 = surface.ContinentalCrust == null ? continentArea : footprint, OceanicLandKm2 = oceanLand,
				SubmergedContinentalAreaKm2 = submerged, ThickenedEquivalentAreaKm2 = thickened, ThinnedEquivalentAreaKm2 = thinned,
				ContinentalAreaKm2 = continentArea, LowlandFraction = lowArea / landArea, MountainFraction = highArea / landArea,
				MedianHeightM = median, MaximumHeightM = surface.HeightM.Max(),
				LandWidthProxyKm = landCoast > 0 ? 2 * landArea / landCoast : 0,
				ContinentalWidthProxyKm = continentalMargin > 0 ? 2 * continentArea / continentalMargin : 0,
				ActivePlates = surface.PlateOfCell.Distinct().Count(),
				BoundaryRelativeRmsKmPerRound = step?.RelativeRmsKm, Motion = step, Orogeny = orogenyBudget,
				SedimentKm3 = surface.ContinentalCrust?.Sum(column => column.SedimentKm3) ?? 0,
				ErodedBedrockKm3 = surface.ContinentalCrust?.Sum(column => column.ErodedBedrockKm3) ?? 0,
				ArcAccretionKm3 = accreted, CrustVolumeRatio = surface.ContinentalCrust?.Sum(column => column.SolidVolumeKm3) / (initialVolume + accreted) ?? 1 };
		}
	}
}
