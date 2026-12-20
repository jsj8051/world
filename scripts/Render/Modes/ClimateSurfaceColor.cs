using Godot;

namespace World.Render;

/// <summary>用明度区分海陆，让两侧都能读出气候色带的变化。</summary>
internal static class ClimateSurfaceColor
{
	public const string Legend = "同值时陆地较亮、海洋较暗";

	public static Color Apply(Color fieldColor, bool isLand) =>
		isLand ? fieldColor.Lightened(0.20f) : fieldColor.Darkened(0.30f);
}
