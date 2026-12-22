using World.Utils;
using World.H3Grid;

namespace World.Logic;

/// <summary>从海岸和指定内流终点按高程扩展，返回供地形疏通使用的临时溢流面。</summary>
internal static class BasinSpillSurface
{
	internal const float DescentEpsilonM = 1e-3f;

	internal static float[] Build(Ball ball, float[] heightM, float seaLevelM, bool[] inlandTerminals = null)
	{
		var surface = (float[])heightM.Clone();
		new PriorityFlood(ball).Fill(surface, seaLevelM, DescentEpsilonM, inlandTerminals);
		return surface;
	}
}
