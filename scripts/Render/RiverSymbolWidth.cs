using System;

namespace World.Render;

/// <summary>河道符号的屏幕宽度；从细支流到大河逐步加宽。</summary>
public static class RiverSymbolWidth
{
	public static float ForDischarge(double cubicMetersPerSecond)
	{
		if (!double.IsFinite(cubicMetersPerSecond)) return .9f; // 旧地图由显示等级补足线宽。
		double decades = Math.Clamp(Math.Log10(Math.Max(10, cubicMetersPerSecond)) - 1, 0, 4);
		return (float)(.9 + .45 * decades + .08 * decades * decades);
	}
}
