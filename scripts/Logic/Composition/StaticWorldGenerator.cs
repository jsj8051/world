using System;
using System.Threading;
using World.Data;
using World.Data.Work;
using World.H3Grid;

namespace World.Logic;

/// <summary>从地貌、生态气候分区和河网生成可保存的地图。</summary>
public static class StaticWorldGenerator
{
	public static IWorldFactsSource Generate(Ball ball, WorldSpec spec, CancellationToken cancellation = default,
		StaticTerrainStyle style = StaticTerrainStyle.FixedCoast,
		Action<WorkSignal> report = null, bool timing = false)
	{
		cancellation.ThrowIfCancellationRequested();
		ArgumentNullException.ThrowIfNull(ball);
		return Generate(ball, new WorldGenerationPlan(spec, style), cancellation, report, timing);
	}

	internal static IWorldFactsSource Generate(Ball ball, WorldGenerationPlan plan,
		CancellationToken cancellation, Action<WorkSignal> report, bool timing = false)
	{
		var flow = new GeographyFlow(ball, plan, cancellation);
		return new FixedWorldFactsSource(flow.Run(GeographyFlow.World, report: report, timing: timing).Result);
	}

	/// <summary>从本轮生成记录重放整图。恢复 v4 已发布事实走独立的导入入口。</summary>
	public static IWorldFactsSource Replay(Ball grid, GenerationRecord record, CancellationToken cancellation = default)
	{
		ArgumentNullException.ThrowIfNull(record);
		ArgumentNullException.ThrowIfNull(grid);
		cancellation.ThrowIfCancellationRequested();
		var flow = new GeographyFlow(grid, record.Restore(grid), cancellation);
		return new FixedWorldFactsSource(flow.Run(GeographyFlow.World, replay: record).Result);
	}
}
