using System.Collections.Generic;
using System.Linq;
using World.Render;

namespace World.Tests;

internal static class MapZoomControllerTests
{
    internal static void SwitchesAtDirectionalThresholds()
    {
        var zoom = new MapZoomController();
        var observed = new List<MapZoomLevel>();
        zoom.Changed += level =>
        {
            Program.True(zoom.Current == level, "通知时应已更新当前视距");
            observed.Add(level);
        };

        CheckLevel(MapZoomLevel.Medium, 1.70f, 1.31f);
        CheckLevel(MapZoomLevel.Near, 1.30f, 1.02f, 1.34f, 1.30f);
        CheckLevel(MapZoomLevel.Medium, 1.35f, 2.39f);
        CheckLevel(MapZoomLevel.Far, 2.40f, 5f, 2.31f, 2.40f);
        CheckLevel(MapZoomLevel.Medium, 2.30f, 1.70f);

        Program.True(observed.SequenceEqual(new[]
        {
            MapZoomLevel.Near, MapZoomLevel.Medium, MapZoomLevel.Far, MapZoomLevel.Medium
        }), "只在越过进入或退出边界时切档，边界附近往返应保留原档");

        void CheckLevel(MapZoomLevel expected, params float[] ratios)
        {
            foreach (float ratio in ratios)
            {
                zoom.UpdateDistance(ratio, 1f);
                Program.True(zoom.Current == expected, $"距离为 {ratio}R 时应为 {expected}");
            }
        }
    }

    internal static void UsesRelativeDistanceAndSkipsIntermediateLevels()
    {
        var zoom = new MapZoomController();
        var observed = new List<MapZoomLevel>();
        zoom.Changed += observed.Add;
        zoom.UpdateDistance(17f, 10f);
        Program.True(zoom.Current == MapZoomLevel.Medium, "默认取景应为中景");
        zoom.UpdateDistance(12f, 10f);
        zoom.UpdateDistance(120f, 100f);
        zoom.UpdateDistance(float.NaN, 100f);
        zoom.UpdateDistance(120f, 0f);
        zoom.UpdateDistance(30f, 10f);
        zoom.UpdateDistance(3f, 1f);
        zoom.UpdateDistance(1.02f, 1f);
        Program.True(observed.SequenceEqual(new[]
        {
            MapZoomLevel.Near, MapZoomLevel.Far, MapZoomLevel.Near
        }), "同比缩放、无效采样不切档，远近跳转不应发布中间档");
    }
}
