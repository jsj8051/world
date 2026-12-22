using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using World.Application.Loading;
using World.Data;
using World.Logic;
using World.Render;

namespace World.Tests;

/// <summary>固定生产地图，分开计量流线生成与三页轮换打包。按上传顺序校验实例和全部纹素。</summary>
internal static class FlowPreparationProfile
{
	const double MiB = 1024 * 1024;

	internal static int Run()
	{
		var facts = new WorldGenerationJob().Run(new WorldSpec { Seed = 42 }, new WorldGenerationOptions(4), default).Source.Facts;
		var workspace = new FlowWorkspace();
		foreach (int month in new[] { 0, 7, 8, 9, 7, 0 })
			Measure($"wind/{month}", new WindLineBuilder(facts, month, WindKind.Surface, default), workspace);
		Measure("current", new CurrentLineBuilder(facts, default), workspace);
		Measure("wind/7", new WindLineBuilder(facts, 7, WindKind.Surface, default), workspace);
		return 0;
	}

	static void Measure(string name, FlowLineBuilder builder, FlowWorkspace workspace)
	{
		using var fingerprint = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var startPause = GC.GetTotalPauseDuration();
		long before = GC.GetTotalAllocatedBytes(true);
		long start = Stopwatch.GetTimestamp();
		var plan = workspace.Build(builder);
		var tracing = Stopwatch.GetElapsedTime(start);
		long traced = GC.GetTotalAllocatedBytes(true) - before;
		fingerprint.AppendData(MemoryMarshal.AsBytes(plan.Instances.AsSpan()));
		before = GC.GetTotalAllocatedBytes(true);
		using var pages = workspace.Prefetch(plan);
		Action<FlowMeshBuffer> append = page => fingerprint.AppendData(page.Pixels);
		while (!pages.Complete)
			if (!pages.TryConsume(append)) Thread.Sleep(1);
		long packed = GC.GetTotalAllocatedBytes(true) - before;
		var pause = GC.GetTotalPauseDuration() - startPause;
		Console.WriteLine($"{name} lines={plan.Instances.Length / FlowMeshPlan.InstanceFloats} pages={plan.Count} " +
			$"build={tracing.TotalMilliseconds:F1}ms allocated={traced / MiB:F2}+{packed / MiB:F2}MiB " +
			$"gc={pause.TotalMilliseconds:F2}ms sha256={Convert.ToHexString(fingerprint.GetHashAndReset())}");
	}
}
