using World.Data;

namespace World.Logic;

/// <summary>从地形生成基准米换算到最终米的倍率。</summary>
internal static class ElevationScale
{
	internal static float From(TerrainSpec spec) => spec.VerticalScale > 0f ? spec.VerticalScale : 1f;
}
