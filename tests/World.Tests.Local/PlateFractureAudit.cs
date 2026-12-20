using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class PlateFractureAudit
{
	internal static void Run(int resolution, int rounds, string output)
	{
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var simulation = new WorldGenSimulation(resolution, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var records = new List<object>();
		var previous = plate.PlateOfCell;
		long allocated = GC.GetTotalAllocatedBytes(true);
		for (int round = 1; round <= rounds; round++)
		{
			var watch = Stopwatch.StartNew();
			var candidate = generation.PrepareNext(default);
			generation.Commit(candidate);
			watch.Stop();
			var surface = candidate.Round.Candidate.Surface;
			var raw = candidate.Round.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
			var mechanics = candidate.Round.Data.Read<PlateMechanicsModule.Result>(PlateMechanicsModule.ModuleId);
			var topology = candidate.Round.Data.Read<PlateTopologyModule.Result>(PlateTopologyModule.ModuleId);
			var owners = surface.PlateOfCell;
			var area = new int[candidate.Round.Candidate.Plates.Count];
			var perimeter = new int[area.Length];
			int changed = 0, thin = 0, rawChanged = 0, topologyChanged = 0, thinConnections = 0;
			for (int cell = 0; cell < owners.Count; cell++)
			{
				area[owners[cell]]++;
				if (owners[cell] != previous[cell]) changed++;
				if (raw.Surface.PlateOfCell[cell] != previous[cell]) rawChanged++;
				if (owners[cell] != raw.Surface.PlateOfCell[cell]) topologyChanged++;
				bool boundary = false;
				int sameNeighbors = 0;
				foreach (int neighbor in simulation.Ball.CellNeighbors[cell])
					if (owners[cell] != owners[neighbor]) { perimeter[owners[cell]]++; boundary = true; }
					else sameNeighbors++;
				if (boundary) thin++;
				if (sameNeighbors <= 2) thinConnections++;
			}
			records.Add(new { Round = round, Milliseconds = watch.Elapsed.TotalMilliseconds,
				ActivePlates = area.Count(count => count > 0), PlateTable = area.Length,
				ChangedCells = changed, BoundaryCells = thin, Areas = area, Perimeters = perimeter,
				TransportChangedCells = rawChanged, TopologyChangedCells = topologyChanged, ThinConnectionCells = thinConnections,
				RawComponents = Components(raw.Surface.PlateOfCell), FinalComponents = Components(owners),
				StressNodes = mechanics.NodeCount, mechanics.Iterations, mechanics.RelativeResidual,
				MaximumDamage = mechanics.Damage.Values.Max(), FracturedParent = topology.FracturedParent,
				FactsFingerprint = Fingerprint(candidate),
				ContinentalVolumeKm3 = surface.ContinentalCrust.Sum(column => column.VolumeKm3) });
			previous = owners.ToArray();
			Console.WriteLine($"  fracture audit res{resolution} round {round}: {watch.Elapsed.TotalMilliseconds:F0} ms, {area.Count(count => count > 0)} plates");
		}
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
		File.WriteAllText(output, JsonSerializer.Serialize(new { Resolution = resolution,
			Cells = previous.Length, AllocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated,
			PeakWorkingSetBytes = Process.GetCurrentProcess().PeakWorkingSet64, Rounds = records },
			new JsonSerializerOptions { WriteIndented = true }));

		int Components(IReadOnlyList<int> owners)
		{
			var visited = new bool[owners.Count]; var queue = new Queue<int>(); int components = 0;
			for (int start = 0; start < owners.Count; start++)
			{
				if (visited[start]) continue;
				components++; visited[start] = true; queue.Enqueue(start);
				while (queue.TryDequeue(out int cell))
					foreach (int neighbor in simulation.Ball.CellNeighbors[cell])
						if (!visited[neighbor] && owners[neighbor] == owners[cell]) { visited[neighbor] = true; queue.Enqueue(neighbor); }
			}
			return components;
		}
	}

	internal static string Fingerprint(WorldSculptingGeneration.Candidate candidate)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var facts = candidate.Presentation.Facts;
		Add(facts.PlateOfCell); Add(facts.HeightM); Add(facts.FinalLandmassId);
		Add(facts.TemperatureC); Add(facts.PrecipitationMm); Add(facts.PressureAnnualHpa);
		Add(facts.OceanCurrentDirection); Add(facts.OceanCurrentWarmth); Add(facts.OceanCurrentStrength);
		foreach (var month in facts.TemperatureMonthlyC) Add(month);
		foreach (var month in facts.PrecipitationMonthlyMm) Add(month);
		foreach (var month in facts.PressureMonthlyHpa) Add(month);
		foreach (var month in facts.Wind.Low.Monthly) Add(month);
		foreach (var month in facts.Wind.Surface.Monthly) Add(month);
		foreach (var month in facts.Wind.Free.Monthly) Add(month);
		var water = candidate.Round.Data.Read<WaterCycleSculptingModule.Result>(WaterCycleSculptingModule.ModuleId).Water;
		var retained = candidate.Round.Candidate.ModuleStates.Find<PlanetWaterState>();
		Add(retained.SoilKm3.ToArray()); Add(retained.SkyKm3.ToArray());
		Add(retained.GroundwaterKm3.ToArray()); Add(retained.StandingKm3.ToArray());
		Add(new[] { retained.OceanKm3 }); Add(water.RunoffMm); Add(water.EvaporationMm);
		foreach (var month in water.MonthlyDischargeM3s) Add(month);
		return Convert.ToHexString(hash.GetHashAndReset());
		void Add<T>(T[] values) where T : unmanaged => hash.AppendData(MemoryMarshal.AsBytes(values.AsSpan()));
	}
}
