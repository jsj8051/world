using World.Data;
using World.Utils;
using World.H3Grid;

namespace World.Logic;

/// <summary>原生板块和边界。生成与导入共用这组结果，逐格数组发布后只读。</summary>
public sealed record PlateFacts(Ball Grid, ReadOnlyColumn<int> PlateOfCell, ReadOnlyColumn<Plate> Plates, CrustField Crust,
	PlateBoundarySet Boundaries, PlateBoundaryFields Boundary);

/// <summary>按已选布局生成的板块，后续地形合成沿用该布局。</summary>
internal sealed record GeneratedPlates(PlateFacts Facts, ContinentLayout Layout);
