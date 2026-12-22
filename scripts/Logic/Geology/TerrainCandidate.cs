using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>定形前的高程与地貌。整图定形只读这两列，可复用候选地表。</summary>
internal sealed class TerrainCandidate(Ball grid, float seaLevelM, float[] heightM, TerrainRegion[] regions)
{
	internal Ball Grid { get; } = grid;
	internal float SeaLevelM { get; } = seaLevelM;
	internal ReadOnlyColumn<float> HeightM { get; } = ReadOnlyColumn.Own(heightM);
	internal ReadOnlyColumn<TerrainRegion> Regions { get; } = ReadOnlyColumn.Own(regions);
}
