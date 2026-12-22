using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using World.Application.Generation;
using World.Application.Loading;
using World.Data;
using World.Data.Work;

namespace World.Tests;

/// <summary>在正式任务的阶段边界计时。计时区间内不制图、不写文件、不主动触发 GC。</summary>
internal static class WorldGenerationProfile
{
	static readonly (ContinentLayout Layout, int Seed)[] Samples =
	[
		(ContinentLayout.Earthlike, 42),
		(ContinentLayout.Pangea, 7),
		(ContinentLayout.Archipelago, 123),
		(ContinentLayout.ManyContinents, 501405)
	];

	readonly record struct Reading(long Timestamp, TimeSpan Cpu, long Allocated, TimeSpan Pause)
	{
		internal static Reading Now(Process process) => new(Stopwatch.GetTimestamp(), process.TotalProcessorTime,
			GC.GetTotalAllocatedBytes(true), GC.GetTotalPauseDuration());
	}

	internal static void Run(string path, int rounds)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(rounds, 1);
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		using var output = new StreamWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
		output.WriteLine("round,layout,seed,stage,elapsedMs,cpuMs,allocatedMiB,gcPauseMs");
		using var process = Process.GetCurrentProcess();
		for (int round = 1; round <= rounds; round++)
		foreach (var (layout, seed) in Samples)
		{
			var spec = new WorldSpec { Layout = layout, Seed = seed };
			var job = new WorldGenerationJob();
			var marks = new List<(string Stage, Reading Start)>(8);
			job.Signal += signal =>
			{
				if (signal.Kind is WorkSignalKind.StageStarted or WorkSignalKind.JobCompleted)
					marks.Add((signal.StageId, Reading.Now(process)));
			};
			var result = job.Run(spec, WorldGenerationPresets.Production, default);
			for (int i = 1; i < marks.Count; i++)
				Write(marks[i - 1].Stage, marks[i - 1].Start, marks[i].Start);
			Write("total", marks[0].Start, marks[^1].Start);
			output.Flush();
			GC.KeepAlive(result);

			void Write(string stage, Reading begin, Reading end)
			{
				double ms = Stopwatch.GetElapsedTime(begin.Timestamp, end.Timestamp).TotalMilliseconds;
				double cpu = (end.Cpu - begin.Cpu).TotalMilliseconds;
				double mib = (end.Allocated - begin.Allocated) / 1048576d;
				double pause = (end.Pause - begin.Pause).TotalMilliseconds;
				output.WriteLine(FormattableString.Invariant(
					$"{round},{layout},{seed},{stage},{ms:F2},{cpu:F2},{mib:F2},{pause:F2}"));
			}
		}
	}
}
