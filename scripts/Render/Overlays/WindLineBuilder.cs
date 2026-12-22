using System;
using System.Threading;
using Godot;
using World.Logic;

namespace World.Render;

/// <summary>从固定的风层与月份生成风丝，用实际风速控制各段疏密。</summary>
internal sealed class WindLineBuilder(WorldFacts facts, int month, WindKind kind, CancellationToken token)
	: FlowLineBuilder(facts.Ball, token)
{
	float[] _strength;
	internal static readonly Color LineColor = new(0.93f, 0.97f, 1f);
	protected override int SeedCount => 5200;
	protected override float MinSpeedMul => 0.35f;
	protected override float FilledSpeed => 0.08f;
	protected override float MinSeedSpeed => 0.30f;

	/// <summary>按固定的 0–1 风速计算保留比例。平方根曲线让弱风区仍可辨认，静风不画。</summary>
	internal static float DensityAt(float speed) => MathF.Sqrt(Math.Clamp(speed, 0f, 1f));

	protected override Func<FlowPoint, FlowStyle> CaptureStyle()
	{
		var speeds = _strength;
		return point => new FlowStyle(LineColor, 1.65f, DensityAt(speeds[point.Cell]));
	}

	protected override bool PrepareField()
	{
		var set = facts.Wind.Get(kind);
		if (month < 0 || month > set.MonthCount) return false;
		var wind = set.VectorsAt(month);
		var annualSpeed = month == 0 ? set.AnnualSpeed : null;
		_strength = Workspace.WindStrength;
		// 第一遍平滑写入独立数组，第二遍才覆盖原始方向。
		var directions = Workspace.Directions;
		for (int i = 0; i < wind.Length; i++)
		{
			if ((i & 2047) == 0) Cancellation.ThrowIfCancellationRequested();
			float len = wind[i].Length();
			_strength[i] = Mathf.Clamp(annualSpeed?[i] ?? len, 0f, 1f);
			directions[i] = len > WindMode.DirectionThreshold ? wind[i] / len : default;
		}

		BuildField(directions, _strength);
		return true;
	}
}
