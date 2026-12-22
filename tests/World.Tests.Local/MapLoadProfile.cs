using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using World.Application.Loading;
using World.Data;
using World.Data.Maps;
using World.Data.Work;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>按进程测量一次生成或读档。采样结束后再遍历结果，避免校验影响峰值。</summary>
internal static class MapLoadProfile
{
	const double MiB = 1024.0 * 1024.0;

	internal static int Run(string path)
	{
		using var process = Process.GetCurrentProcess();
		string stage = path == null ? "grid" : "decode";
		var start = Stopwatch.StartNew();
		long allocated = GC.GetTotalAllocatedBytes();
		var cpu = process.TotalProcessorTime;
		var task = Task.Run(() =>
		{
			if (path != null)
			{
				var snapshot = MapPackageReader.Read(path);
				Volatile.Write(ref stage, "facts");
				return ImportedWorldFactsFactory.Build(snapshot).Facts;
			}
			var job = new WorldGenerationJob();
			job.Signal += signal =>
			{
				if (signal.Kind == WorkSignalKind.StageStarted) Volatile.Write(ref stage, signal.StageId);
			};
			return job.Run(new WorldSpec { Seed = 42 }, new WorldGenerationOptions(4), default).Source.Facts;
		});
		string current = stage;
		long managedPeak = 0, workingPeak = 0, totalManagedPeak = 0;
		int workers = 0;
		var interval = start.Elapsed;
		var cpuAtStart = cpu;
		while (true)
		{
			bool done = task.IsCompleted;
			process.Refresh();
			var next = Volatile.Read(ref stage);
			managedPeak = Math.Max(managedPeak, GC.GetTotalMemory(false));
			workingPeak = Math.Max(workingPeak, process.WorkingSet64);
			workers = Math.Max(workers, ThreadPool.ThreadCount);
			if (done || next != current)
			{
				var elapsed = start.Elapsed - interval;
				var active = (process.TotalProcessorTime - cpuAtStart).TotalSeconds / elapsed.TotalSeconds;
				Console.WriteLine($"[LOAD] {current} ms={elapsed.TotalMilliseconds:F0} cpu={active:F1} pool={workers} managed={managedPeak / MiB:F1}MiB working={workingPeak / MiB:F1}MiB");
				totalManagedPeak = Math.Max(totalManagedPeak, managedPeak);
				if (done) break;
				current = next;
				interval = start.Elapsed;
				cpuAtStart = process.TotalProcessorTime;
				managedPeak = workingPeak = workers = 0;
			}
			Thread.Sleep(20);
		}
		var facts = task.GetAwaiter().GetResult();
		Console.WriteLine($"[LOAD] total ms={start.ElapsedMilliseconds} cpu_ms={(process.TotalProcessorTime - cpu).TotalMilliseconds:F0} " +
			$"allocated={(GC.GetTotalAllocatedBytes() - allocated) / MiB:F1}MiB managed={totalManagedPeak / MiB:F1}MiB peak={process.PeakWorkingSet64 / MiB:F1}MiB");
		Console.WriteLine($"[LOAD] cells={facts.Ball.CellIds.Length} digest={Digest(facts)}");
		return 0;
	}

	static string Digest(WorldFacts facts)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		void Add<T>(ReadOnlyColumn<T> array) where T : unmanaged => hash.AppendData(MemoryMarshal.AsBytes(array.AsSpan()));
		Add(facts.Ball.CellIds);
		Add(facts.HeightM);
		Add(facts.PlateOfCell);
		Add(facts.FinalLand);
		hash.AppendData(new EnvironmentSnapshot(facts.EnvironmentByCell, facts.Circulation).Encode());
		Add(facts.Rivers.Downstream);
		Add(facts.Rivers.RunoffAccumKm3);
		Add(facts.Rivers.SeasonalRunoffKm3);
		return Convert.ToHexString(hash.GetHashAndReset());
	}
}
