using System;
using World.Render;

namespace World.Tests;

/// <summary>场景检查按类型选择模式，增删地图按钮时无需同步修改下标。</summary>
internal static class MapModeSelection
{
	internal static void SelectMode<T>(this MapModeController controller) where T : MapMode
	{
		for (int i = 0; i < controller.Modes.Count; i++)
		{
			if (controller.Modes[i] is not T) continue;
			controller.SelectMode(i);
			return;
		}
		throw new InvalidOperationException($"未注册地图模式 {typeof(T).Name}");
	}
}
