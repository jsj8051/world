using World.Data;

namespace World.Logic;

/// <summary>按地表格序持有已分类或从存档恢复的柯本值，海洋与湖面为空。</summary>
internal sealed class BiomeFacts(SurfaceMap surface, ClimateFacts climate, BiomeType?[] koppen)
{
	internal SurfaceMap Surface => surface;
	internal ClimateFacts Climate => climate;
	internal int Count => koppen.Length;
	internal BiomeType? this[int cell] => koppen[cell];
}
