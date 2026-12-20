using Godot;
using World.Logic;

namespace World.Render;

internal sealed partial class WindFlowOverlay : FlowParticleOverlay, IMapLayer
{
	protected override float CycleU => 0.28f;
	protected override float CometRate => 0.9f;
	protected override string LogTag => "[WIND]";
	protected override float LutDutyBase => 0.62f;
	protected override float LutDutyStep => 0.04f;
	protected override float LutPowerBase => 1.00f;
	protected override float LutPowerStep => 0.10f;
	protected override float LutTailAmplitude => 0.55f;

	protected override void ConfigureMaterial(ShaderMaterial material)
		=> material.SetShaderParameter("u_base", 0.03f);   // 只留一条极淡的风路，近景不至于空；风丝仍是主角

	public void SetContext(WorldFacts facts, MapMode mode)
	{
		if (facts == null || mode is not WindMode wind) { HideFlow(); return; }
		int month = wind.SelectedMonth;
		WindKind kind = wind.SelectedKind;
		RequestFlow(facts, (month, (int)kind), token => new WindLineBuilder(facts, month, kind, token).Build());
	}
}
