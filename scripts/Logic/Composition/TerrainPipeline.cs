using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>合成候选地表，再以确定的河谷和岸线生成最终地形。</summary>
internal static class TerrainPipeline
{
	internal static (TerrainCandidate Candidate, TectonicInfluenceSet Tectonic) ComposeCandidate(Ball ball, GeneratedPlates generated, int seed,
		TerrainSpec terrain, OceanFloorSpec oceanFloor, SurfaceShaping shaping, CancellationToken cancellation)
	{
		var plate = generated.Facts;
		if (plate.Grid != ball)
			throw new System.ArgumentException("板块与候选地表的网格不一致", nameof(generated));
		var (height, continental, inland) = BaseSurface.Build(ball, seed, terrain,
			oceanFloor, plate.Crust, generated.Layout);
		cancellation.ThrowIfCancellationRequested();
		var tectonic = TectonicInfluenceOps.Build(ball, plate);
		cancellation.ThrowIfCancellationRequested();

		// 造山算子使用基准米，原始地表与对外发布的地表使用最终米。
		float scale = ElevationScale.From(terrain);
		float sea = terrain.SeaLevelM;
		height = shaping.Coast(ball, seed, height, sea, scale, generated.Layout, plate.Crust);
		cancellation.ThrowIfCancellationRequested();
		var highlands = HighlandOps.Build(ball, seed, terrain, continental,
			height, inland, plate, tectonic);
		cancellation.ThrowIfCancellationRequested();
		var (regions, surface) = TerrainRegions.Generate(ball, height, highlands, sea, scale, seed);
		surface = shaping.Relief(ball, surface, highlands, seed, terrain);
		cancellation.ThrowIfCancellationRequested();
		return (new TerrainCandidate(ball, sea, surface, regions), tectonic);
	}

	internal static ShapedTerrain Shape(Ball grid, TerrainCandidate candidate, HydrologyRoutingPlan initial,
		float sea, float incisionM, RiverbedShaping shaping, CancellationToken token)
	{
		// 允许在同一候选高程上调整海平面，但必须已按新海平面重新疏通、选路。
		if (candidate.Grid != grid || initial.Grid != grid || initial.SeaLevelM != sea)
			throw new System.ArgumentException("候选地表、初始路由与定形的网格或海平面不一致");
		var height = shaping.Shape(initial.ForCarving(), incisionM);
		token.ThrowIfCancellationRequested();
		var final = initial.OnCarvedSurface(height);
		var geometry = TerrainFacts.FromOwnedHeight(grid, height, sea);
		return new ShapedTerrain(ClassifiedTerrain.AfterCarving(geometry, candidate.Regions.AsSpan()), final);
	}
}
