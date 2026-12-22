using World.Data;

namespace World.Logic;

/// <summary>径流沿用实际气候。导入只声明已恢复的事实，不补造选路记录。</summary>
internal sealed class RunoffSource
{
	internal ClimateFacts Climate { get; }
	internal RoutingOrigin Routing { get; }
	internal AlgorithmChoice Rule { get; }

	RunoffSource(ClimateFacts climate, RoutingOrigin routing, AlgorithmChoice rule)
		=> (Climate, Routing, Rule) = (climate, routing, rule);

	internal static RunoffSource Generated(ClimateFacts climate, RoutingOrigin routing, AlgorithmChoice rule) =>
		new(climate, routing, rule);

	internal static RunoffSource Restore(ClimateFacts climate)
	{
		if (climate.Terrain.Origin != TerrainOrigin.Imported)
			throw new System.ArgumentException("恢复水文必须使用导入的气候", nameof(climate));
		return new RunoffSource(climate, null, null);
	}
}

/// <summary>地貌和地形由实际汇流来源确定，不能在装配时另行指定。</summary>
internal sealed class HydrologyFacts(RiverNetwork rivers, RiverGraph topology, RiverGeometry lines,
	BasinGraph basins, LakeState lakes, WaterTopology water)
{
	internal ClimateFacts Climate { get; } = rivers.Source?.Climate
		?? throw new System.ArgumentException("水文缺少气候来源", nameof(rivers));
	internal TerrainFacts Terrain => Climate.Terrain.Geometry;
	internal RiverNetwork Rivers { get; } = rivers;
	internal RiverGraph RiverTopology { get; } = topology;
	internal RiverGeometry RiverLines { get; } = lines;
	internal BasinGraph Basins { get; } = basins;
	internal LakeState Lakes { get; } = lakes;
	internal WaterTopology WaterSystem { get; } = water;
}
