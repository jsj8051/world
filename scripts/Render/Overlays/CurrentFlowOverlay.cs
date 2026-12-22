using World.Logic;

namespace World.Render;

internal sealed partial class CurrentFlowOverlay : FlowParticleOverlay
{
	internal CurrentFlowOverlay(FlowWorkspaceCache workspaces) : base(workspaces, cacheSlots: 1, cacheMiB: 32) { }

	protected override string MaterialPath => "res://shaders/ocean_current_flow.tres";

	public override MapOverlay Overlay => MapOverlay.OceanCurrent;

	protected override void SetFlow(WorldFacts facts, MapMode mode, bool enabled)
	{
		if (!enabled || facts == null) { HideFlow(facts); return; }
		RequestFlow(facts, default, token => new CurrentLineBuilder(facts, token));
	}
}
