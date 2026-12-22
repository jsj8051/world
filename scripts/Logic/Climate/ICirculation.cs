using World.Data;

namespace World.Logic;

/// <summary>绑定到同一地貌与气候的只读查询。获取设置或风层不求值月场和洋流。</summary>
internal interface ICirculation
{
	AlgorithmChoice Algorithm { get; }
	ClassifiedTerrain Terrain { get; }
	ClimateFacts Climate { get; }
	CirculationSettings Settings { get; }
	WindField Wind { get; }
	OceanCurrentModel Ocean { get; }
}
