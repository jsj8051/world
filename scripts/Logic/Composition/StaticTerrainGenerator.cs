using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

internal static class StaticTerrainGenerator
{
	internal static (GeneratedPlates Plate, ClassifiedTerrain Terrain) Generate(
		Ball ball, WorldSpec spec, CancellationToken cancellation = default,
		StaticTerrainStyle style = StaticTerrainStyle.FixedCoast)
	{
		var flow = new GeographyFlow(ball, new WorldGenerationPlan(spec, style), cancellation);
		var result = flow.Run(GeographyFlow.Standalone).Result;
		return (result.Plates, result.Terrain);
	}
}
