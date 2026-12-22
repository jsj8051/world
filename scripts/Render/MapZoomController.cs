using System;

namespace World.Render;

public enum MapZoomLevel
{
    Far,
    Medium,
    Near
}

/// <summary>按相机到球心的相对距离判定地图视距。主题选择和网格精度由各自的控制器负责。</summary>
public sealed class MapZoomController
{
    // 以星球半径为单位。进入和退出使用不同阈值，避免在边界附近反复切换。
    const float EnterNear = 1.30f;
    const float LeaveNear = 1.35f;
    const float LeaveFar = 2.30f;
    const float EnterFar = 2.40f;

    public MapZoomLevel Current { get; private set; } = MapZoomLevel.Medium;
    public event Action<MapZoomLevel> Changed;

    internal void UpdateDistance(float distanceToCenter, float radius)
    {
        if (!float.IsFinite(distanceToCenter) || distanceToCenter <= 0f ||
            !float.IsFinite(radius) || radius <= 0f) return;

        float ratio = distanceToCenter / radius;
        MapZoomLevel next = ratio switch
        {
            <= EnterNear => MapZoomLevel.Near,
            >= EnterFar => MapZoomLevel.Far,
            < LeaveNear when Current == MapZoomLevel.Near => MapZoomLevel.Near,
            > LeaveFar when Current == MapZoomLevel.Far => MapZoomLevel.Far,
            _ => MapZoomLevel.Medium
        };
        if (next == Current) return;
        Current = next;
        Changed?.Invoke(next);
    }
}
