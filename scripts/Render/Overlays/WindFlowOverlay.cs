using World.Logic;

namespace World.Render;

internal sealed partial class WindFlowOverlay : FlowParticleOverlay
{
	internal WindFlowOverlay(FlowWorkspaceCache workspaces) : base(workspaces, cacheSlots: 6, cacheMiB: 96) { }

	protected override string MaterialPath => "res://shaders/wind_flow.tres";

	public override MapOverlay Overlay => MapOverlay.Wind;

	protected override void SetFlow(WorldFacts facts, MapMode mode, bool enabled)
	{
		if (!enabled || facts == null) { HideFlow(facts); return; }
		int month = mode.SelectedMonth;
		WindKind kind = mode is WindMode wind ? wind.SelectedKind : WindKind.Surface;
		RequestFlow(facts, (month, (int)kind), token => new WindLineBuilder(facts, month, kind, token));
	}
}
