using World.Application.Loading;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

/// <summary>通过正常的地图任务生成诊断样本。部分对照实验还需要未造山的海陆基底。</summary>
internal static class MapSamples
{
	internal static IWorldFactsSource Generate(int resolution, WorldSpec spec)
		=> new WorldGenerationJob().Run(spec, new WorldGenerationOptions(resolution), default).Source;

	internal static (PlateFacts Plate, TerrainFacts Terrain) BaseSurface(Ball ball, WorldSpec spec)
	{
		var flow = new GeographyFlow(ball, new WorldGenerationPlan(spec, StaticTerrainStyle.FixedCoast), default);
		var plates = flow.Run(GeographyFlow.Plates).Result;
		var surface = World.Logic.BaseSurface.Build(ball, spec.Seed, spec.Terrain, spec.OceanFloor,
			plates.Facts.Crust, plates.Layout);
		return (plates.Facts, TerrainFacts.FromHeight(ball, surface.HeightM, spec.Terrain.SeaLevelM));
	}
}
