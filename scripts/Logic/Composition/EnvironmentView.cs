using System;
using System.Collections;
using System.Collections.Generic;
using World.Data;

namespace World.Logic;

/// <summary>按需组合地图的七个环境字段，查询与保存共用，不再分配一份整图环境数组。</summary>
internal sealed class EnvironmentView : IReadOnlyList<CellEnvironment>
{
	internal ClassifiedTerrain Terrain { get; }
	internal ClimateFacts Climate { get; }
	internal SurfaceMap Surface => _biomes.Surface;
	readonly BiomeFacts _biomes;

	internal EnvironmentView(ClassifiedTerrain terrain, ClimateFacts climate, BiomeFacts biomes)
	{
		ArgumentNullException.ThrowIfNull(climate);
		ArgumentNullException.ThrowIfNull(biomes);
		climate.ValidateTerrain(terrain);
		if (biomes.Surface.Terrain != terrain.Geometry)
			throw new ArgumentException("分类使用的地形与环境来源不一致", nameof(biomes));
		if (biomes.Climate != climate || terrain.Regions.Length != climate.Count || biomes.Count != climate.Count)
			throw new ArgumentException("地貌、气候和柯本分区必须逐格对齐");
		Terrain = terrain;
		Climate = climate;
		_biomes = biomes;
	}

	public int Count => Climate.Count;

	public CellEnvironment this[int index]
	{
		get
		{
			var region = Terrain.Regions[index];
			var climate = Climate[index];
			return new CellEnvironment(region.Form, region.Elevation, climate.Temperature, climate.Rainfall,
				climate.Seasons, climate.WetSeason, _biomes[index]);
		}
	}

	public IEnumerator<CellEnvironment> GetEnumerator()
	{
		for (int i = 0; i < Count; i++) yield return this[i];
	}

	IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
