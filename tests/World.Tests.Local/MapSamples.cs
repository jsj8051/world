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

	internal static (PlatePipeline Plate, TerrainPipeline Terrain) BaseSurface(Ball ball, WorldSpec spec)
	{
		var plate = new PlatePipeline();
		plate.Run(ball, spec);
		var terrain = new TerrainPipeline();
		var surface = TerrainManager.BuildBaseSurface(ball, spec, plate.Crust, plate.LandBaseDropM);
		terrain.SetSurface(ball, surface.HeightM, spec.Terrain.SeaLevelM, TerrainPipeline.BuildTectonicInfluence(ball, plate));
		return (plate, terrain);
	}

	internal static TerrainPipeline ReadTerrain(WorldFacts facts)
	{
		var terrain = new TerrainPipeline();
		terrain.LoadSaved(facts.HeightM, facts.FinalLand, facts.FinalLandFraction, facts.FinalLandmassId,
			facts.FinalLandmassCount, facts.FinalDistToCoast, facts.FinalDistToLand, facts.Tectonic);
		return terrain;
	}
}
