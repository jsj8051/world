using System;
using System.Threading;
using World.Data;
using World.Data.Work;
using World.H3Grid;
using World.Logic;

namespace World.Application.Loading;

/// <summary>一次生成只交付可直接查看、保存和导出的地图及其种子。</summary>
internal sealed record WorldGenerationResult(IWorldFactsSource Source, int Seed);

internal sealed class WorldGenerationJob : IWorkSignalSource
{
	public event Action<WorkSignal> Signal;

	internal WorldGenerationResult Run(WorldSpec spec, WorldGenerationOptions options, CancellationToken token)
	{
		ArgumentNullException.ThrowIfNull(spec);
		token.ThrowIfCancellationRequested();
		try
		{
			var plan = new WorldGenerationPlan(spec, StaticTerrainStyle.Regional);
			long timing = WorldBuildProfile.Start();
			Signal?.Invoke(WorkSignal.Started("grid", "构建球面网格"));
			var ball = new Ball(options.Resolution, PlanetGeometry.ProductionRadius, token);
			WorldBuildProfile.Mark(ref timing, "grid ball");
			var source = StaticWorldGenerator.Generate(ball, plan, token, Signal);
			token.ThrowIfCancellationRequested();
			Signal?.Invoke(WorkSignal.Finished());
			token.ThrowIfCancellationRequested();
			return new WorldGenerationResult(source, plan.Settings.Seed);
		}
		catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
		catch (Exception error)
		{
			Signal?.Invoke(WorkSignal.Failed(error.Message));
			throw;
		}
	}
}
