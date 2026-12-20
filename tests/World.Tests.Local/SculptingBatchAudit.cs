using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class SculptingBatchAudit
{
	internal static void Run(int resolution, int rounds, bool batch, string output)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rounds);
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		var simulation = new WorldGenSimulation(resolution, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		WorldSculptingGeneration.Candidate final = null;
		var timings = new List<double>();
		long allocated = GC.GetTotalAllocatedBytes(true);
		for (int round = 1; round <= rounds; round++)
		{
			var watch = Stopwatch.StartNew();
			if (batch && round < rounds) generation.AdvanceState(default);
			else
			{
				final = generation.PrepareNext(default);
				generation.Commit(final);
			}
			watch.Stop();
			timings.Add(watch.Elapsed.TotalMilliseconds);
			Console.WriteLine($"  {(batch ? "batch" : "complete")} res{resolution} round {round}: {watch.Elapsed.TotalMilliseconds:F0} ms");
		}
		long allocatedBytes = GC.GetTotalAllocatedBytes(true) - allocated;
		long peakWorkingSetBytes = Process.GetCurrentProcess().PeakWorkingSet64;
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
		File.WriteAllText(output, JsonSerializer.Serialize(new { Resolution = resolution, Rounds = rounds, Batch = batch,
			Milliseconds = timings, AllocatedBytes = allocatedBytes, PeakWorkingSetBytes = peakWorkingSetBytes,
			FactsFingerprint = PlateFractureAudit.Fingerprint(final) }, new JsonSerializerOptions { WriteIndented = true }));
	}
}
