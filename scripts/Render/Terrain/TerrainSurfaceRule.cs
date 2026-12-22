namespace World.Render;

/// <summary>共享同一岸线和地表网格的材质细节，各自按视距取样。</summary>
public sealed record TerrainSurfaceRule : MapSurfaceRule
{
    public TerrainSurfaceRule() : base(MapSurfaceLayer.Terrain) { }

    public MapZoomStrength Coast { get; init; }
    public MapZoomStrength Relief { get; init; }
    public MapZoomStrength Vegetation { get; init; }
    public MapZoomStrength RegionalTexture { get; init; }
    public MapZoomStrength LocalTexture { get; init; }
}
