using Godot;
using System.Collections.Generic;
using System.Linq;
using World.H3Grid;
using World.Render;

namespace World.Tests;

internal static class TerrainDetailTests
{
    internal static void DetailLevels()
    {
        var surface = (TerrainSurfaceRule)WorldMapLayers.Terrain.SurfaceRule;
        var rivers = (RiverLayerRule)WorldMapLayers.Terrain.RuleFor(MapOverlay.Rivers);
        var thematic = new RiverLayerRule();
        var regional = new MapZoomStrength(0, 1, 1);
        var local = new MapZoomStrength(0, 0, 1);
        Program.True(surface.Vegetation == regional && surface.Coast == regional && surface.Relief == regional &&
            surface.RegionalTexture == regional && surface.LocalTexture == local, "地形材质三档配置错误");
        Program.True(rivers.NaturalBanks && rivers.MainChannels == MapZoomStrength.Full &&
            rivers.RegionalTributaries == regional && rivers.MinorTributaries == local, "地形河网分级错误");
        Program.True(!thematic.NaturalBanks && thematic.MinorTributaries == MapZoomStrength.Full,
            "专题图应保留投影筛选的全部河网");
        var blend = new MapZoomBlend(0.25f, 0.25f, 0.5f);
        Program.True(surface.Relief.Sample(blend) == 0.75f && rivers.MinorTributaries.Sample(blend) == 0.5f,
            "材质与河流分别按自身配置取样");
        Program.True(WorldMapLayers.Terrain.RuleFor(MapOverlay.CellBorders) == null &&
            WorldMapLayers.Terrain.RuleFor(MapOverlay.Villages) == null, "自然地貌不应加载格界和村庄");
    }

    internal static void UniqueCellBorders()
    {
        foreach (int resolution in new[] { 0, 2 })
        {
            var ball = new Ball(resolution, 2f);
            var batches = CellBorderGeometry.Build(ball, default);
            var edges = new HashSet<(Vector3, Vector3)>();
            foreach (var part in batches)
            {
                Program.True(part.Length % 2 == 0, "格边不可跨批断开");
                for (int i = 0; i < part.Length; i += 2)
                    Program.True(part[i] < part[i + 1] && edges.Add((part[i], part[i + 1])), "格边重复或退化");
            }
            Program.True(edges.Count == 3 * ball.CellIds.Length - 6, "闭合球面格边总数错误");
            if (resolution == 2) Program.True(batches.Length > 1, "应跨过上传批次");
            foreach (int i in Enumerable.Range(0, ball.CellIds.Length))
            {
                var ring = CellQuery.RingOrdered(ball.CellIds[i], ball.CellDirs[i], ball.Vertices);
                for (int k = 0; k < ring.Length; k++)
                {
                    var a = ring[k] * ball.Radius;
                    var b = ring[(k + 1) % ring.Length] * ball.Radius;
                    Program.True(edges.Contains(a < b ? (a, b) : (b, a)), "格界与实际格角不符");
                }
            }
        }
    }
}
