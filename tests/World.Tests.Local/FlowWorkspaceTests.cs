using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Render;

namespace World.Tests;

internal static class FlowWorkspaceTests
{
	static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
	static WorldFacts Generate() => StaticWorldGenerator.Generate(new Ball(1, 2f), new WorldSpec()).Facts;

	internal static void ReuseAcrossFields()
	{
		var facts = Generate();
		var originalCurrents = facts.OceanCurrentDirection.ToArray();
		var originalWind = facts.Wind.Surface.Annual.ToArray();
		var cache = new FlowWorkspaceCache();
		var first = cache.Take();
		Program.True(cache.Take() != first, "两个并行请求不应持有同一工作区");
		cache.Return(first);
		Check(() => new WindLineBuilder(facts, 0, WindKind.Surface, default));
		Check(() => new CurrentLineBuilder(facts, default));
		Check(() => new WindLineBuilder(facts, 7, WindKind.Low, default));
		Check(() => new WindLineBuilder(facts, 8, WindKind.Free, default));
		Check(() => new WindLineBuilder(facts, 0, WindKind.Surface, default));
		Program.True(facts.OceanCurrentDirection.SequenceEqual(originalCurrents) &&
			facts.Wind.Surface.Annual.SequenceEqual(originalWind), "平滑时覆盖了世界快照里的方向场");
		cache.Clear();
		Program.True(cache.Take() != first, "清理后不应再持有旧地图的工作区");

		void Check(Func<FlowLineBuilder> create)
		{
			var workspace = cache.Take();
			var fresh = new FlowWorkspace().Build(create());
			var reused = workspace.Build(create());
			Program.True(workspace == first && fresh.Count > 0 && fresh.Count == reused.Count &&
				fresh.Instances.SequenceEqual(reused.Instances), "复用工作区后流线布局或相位错误");
			using var pages = workspace.Prefetch(reused);
			int index = 0;
			Program.True(SpinWait.SpinUntil(() =>
			{
				pages.TryConsume(page => Program.True(page.Pixels.AsSpan().SequenceEqual(
					fresh.PrepareBatch(index++, null, default).Pixels), "流线混入了前一模式的采样数据"));
				return pages.Complete;
			}, Timeout) && index == fresh.Count, "预取页数异常");
			cache.Return(workspace);
		}
	}

	internal static void CancelDuringPacking()
	{
		var facts = Generate();
		var workspace = new FlowWorkspace();
		using var reading = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		using var requested = new ManualResetEventSlim();
		var line = new FlowLine(new[] { new FlowPoint(Vector3.Up, 0, 1), new FlowPoint(Vector3.Right, 1, 1) });
		var old = new FlowMeshPlan([line], 2f, _ =>
		{
			reading.Set();
			if (!release.Wait(Timeout)) throw new TimeoutException();
			return new FlowStyle(Colors.White, 1);
		});
		using var pages = workspace.Prefetch(old);
		Program.True(reading.Wait(Timeout), "旧页未开始打包");
		pages.Dispose();
		var builder = new WindLineBuilder(facts, 6, WindKind.Low, default);
		var next = Task.Run(() =>
		{
			requested.Set();
			return workspace.Build(builder);
		});
		try
		{
			Program.True(requested.Wait(Timeout) && !next.Wait(50), "旧页尚在读取时新请求已覆盖工作区");
		}
		finally { release.Set(); }
		Program.True(next.Wait(Timeout) && next.Result.Count > 0 && !pages.TryConsume(_ => { }),
			"取消后应恢复积分且不交付旧页");
	}
}
