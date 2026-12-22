namespace World.Render;

/// <summary>同一份河道几何可以使用自然河岸或专题线条，并分别控制各级河网。</summary>
public sealed record RiverLayerRule : MapOverlayRule
{
    public RiverLayerRule() : base(MapOverlay.Rivers) { }

    public bool NaturalBanks { get; init; }
    public MapZoomStrength MainChannels { get; init; } = MapZoomStrength.Full;
    public MapZoomStrength RegionalTributaries { get; init; } = MapZoomStrength.Full;
    public MapZoomStrength MinorTributaries { get; init; } = MapZoomStrength.Full;
}
