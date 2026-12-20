using System;
using System.Threading;
using World.Data;
using World.Data.Work;
using World.H3Grid;

namespace World.Logic;

/// <summary>一次性构造静态地表。调用方持有球网格与配置，生成期间不得修改配置。</summary>
public static class StaticTerrainGenerator
{
	public static (PlatePipeline Plate, TerrainPipeline Terrain) Generate(
		Ball ball, WorldSpec spec, CancellationToken cancellation = default,
		StaticTerrainStyle style = StaticTerrainStyle.FixedCoast)
	{
		var (plate, surface, tectonic) = ComposeSurface(ball, spec, cancellation, style);
		var terrain = new TerrainPipeline();
		terrain.SetSurface(ball, surface, spec.Terrain.SeaLevelM, tectonic);
		cancellation.ThrowIfCancellationRequested();
		return (plate, terrain);
	}

	// 生成整图时还会刻谷，陆块与到岸距离只在最终地表上建立一次。
	internal static (PlatePipeline Plate, float[] HeightM, TectonicInfluenceSet Tectonic) ComposeSurface(
		Ball ball, WorldSpec spec, CancellationToken cancellation, StaticTerrainStyle style,
		Action<WorkSignal> report = null)
	{
		if (!Enum.IsDefined(style)) throw new ArgumentOutOfRangeException(nameof(style));
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(spec);
		cancellation.ThrowIfCancellationRequested();
		if (!Enum.IsDefined(spec.Layout)) throw new ArgumentOutOfRangeException(nameof(spec.Layout));

		// 板块管线按传入布局和种子生成陆壳，自动布局也由它统一解析。
		report?.Invoke(WorkSignal.Started("plate", "划分海陆与板块"));
		var plate = new PlatePipeline();
		plate.Run(ball, spec);
		cancellation.ThrowIfCancellationRequested();
		report?.Invoke(WorkSignal.Started("terrain", "塑造海岸、山脉与河谷"));
		var (height, continental, inland) = TerrainManager.BuildBaseSurface(ball, spec, plate.Crust, plate.LandBaseDropM);
		cancellation.ThrowIfCancellationRequested();
		var tectonic = TerrainPipeline.BuildTectonicInfluence(ball, plate);
		cancellation.ThrowIfCancellationRequested();

		// 造山算子使用基准米，原始地表与对外发布的地表使用最终米。
		float scale = TerrainManager.HeightScale(spec.Terrain);
		float sea = spec.Terrain.SeaLevelM;
		if (style == StaticTerrainStyle.Regional)
		{
			var coast = CoastalRelief.Shape(ball, spec.Seed, height, sea, scale);
			InitialInlandSeaOps.Fill(ball, coast, plate.Crust.Type, sea);
			MarinePassages.Reopen(ball, height, coast, sea);
			height = coast;
			cancellation.ThrowIfCancellationRequested();
		}
		var highlands = HighlandOps.Build(ball, spec.Seed, spec.Terrain, continental,
			Array.ConvertAll(height, h => h / scale), inland, plate.Boundaries, plate.Boundary, tectonic, sea / scale);
		cancellation.ThrowIfCancellationRequested();
		var surface = ContinentalReliefComposer.Build(ball, spec.Seed, height, continental, highlands, sea, scale);
		if (style == StaticTerrainStyle.Regional)
			surface = RegionalRelief.Shape(ball, surface, highlands.MountainM, sea, scale);
		cancellation.ThrowIfCancellationRequested();
		return (plate, surface, tectonic);
	}
}
