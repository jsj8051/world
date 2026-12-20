using World.Logic;

namespace World.Render;

internal sealed partial class CurrentFlowOverlay : FlowParticleOverlay, IMapLayer
{
	protected override float CycleU => 0.22f;
	protected override float CometRate => 0.55f;
	protected override string LogTag => "[FLOW]";
	protected override float LutDutyBase => 0.46f;
	protected override float LutDutyStep => 0.04f;
	protected override float LutPowerBase => 1.15f;
	protected override float LutPowerStep => 0.15f;
	protected override float LutTailAmplitude => 0.62f;

	public void SetContext(WorldFacts facts, MapMode mode)
	{
		if (facts == null || mode is not OceanCurrentMode { ShowParticles: true }) { HideFlow(); return; }
		RequestFlow(facts, default, token => new CurrentLineBuilder(facts, token).Build());
	}
}
