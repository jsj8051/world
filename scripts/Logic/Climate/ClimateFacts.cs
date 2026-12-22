using System;
using World.Data;

namespace World.Logic;

/// <summary>逐格气候等级。温度与降水为有序等级，不表示摄氏度或毫米。</summary>
internal readonly record struct CellClimate(TemperatureLevel Temperature, RainfallLevel Rainfall,
	ThermalSeason Seasons, RainSeason WetSeason);

/// <summary>生成时使用的算法、种子和行星设置。模型自行定义其他参数。</summary>
internal abstract record ClimateInputs(AlgorithmChoice Algorithm, int Seed, CirculationSettings Circulation);

/// <summary>接管独占的气候列。外部给定等级和导入值不推断生成参数。</summary>
internal sealed class ClimateFacts
{
	readonly CellClimate[] _cells;
	internal ClassifiedTerrain Terrain { get; }
	internal ClimateInputs Inputs { get; }
	internal CirculationSettings? Circulation { get; }

	internal ClimateFacts(ClassifiedTerrain terrain, CellClimate[] cells, ClimateInputs inputs = null)
		: this(terrain, cells, inputs?.Circulation)
	{
		terrain.RequireGenerationInput();
		Inputs = inputs;
	}

	ClimateFacts(ClassifiedTerrain terrain, CellClimate[] cells, CirculationSettings? circulation)
	{
		if (cells.Length != terrain.Regions.Length)
			throw new ArgumentException("气候与地貌格数不一致", nameof(cells));
		Terrain = terrain;
		_cells = cells;
		Circulation = circulation;
	}

	internal static ClimateFacts Restore(ClassifiedTerrain terrain, CellClimate[] cells, CirculationSettings settings)
	{
		if (terrain.Origin != TerrainOrigin.Imported)
			throw new ArgumentException("恢复气候必须使用同次导入的地貌", nameof(terrain));
		return new ClimateFacts(terrain, cells, settings);
	}

	internal int Count => _cells.Length;
	internal CellClimate this[int cell] => _cells[cell];

	internal void ValidateTerrain(ClassifiedTerrain terrain)
	{
		if (Terrain != terrain)
			throw new ArgumentException("气候依赖的地形或地貌来源不一致", nameof(terrain));
	}
}
