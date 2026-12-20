using System;
using System.Threading;
using Godot;
using World.Logic;

namespace World.Render;

/// <summary>从固定的风层与月份生成风丝，风速和配色共用底图的读数。</summary>
internal sealed class WindLineBuilder(WorldFacts facts, int month, WindKind kind, CancellationToken token)
	: FlowLineBuilder(facts.Ball, token)
{
	float[] _strength;
	protected override int SeedCount => 5200;
	protected override float MinSpeedMul => 0.35f;
	protected override float FilledSpeed => 0.08f;
	protected override float MinSeedSpeed => 0.30f;
	protected override float BaseWidthPx => 1.4f;
	protected override float WidthPerStrengthPx => 0.8f;

	/// <summary>风丝用显示风速（与底色同一个取数口），不用采样出的积分速度。</summary>
	float FieldStrength(int cell) => Mathf.Clamp(_strength[Math.Clamp(cell, 0, _strength.Length - 1)], 0f, 1f);

	/// <summary>风速 → 近白色；强风更亮。速度本身由底图色带表达。</summary>
	protected override Color ColorAt(int cell, float strength)
		=> new Color(0.93f, 0.97f, 1f) * (0.70f + 0.30f * FieldStrength(cell));

	protected override float WidthAt(int cell, float strength)
		=> BaseWidthPx + WidthPerStrengthPx * FieldStrength(cell);

	internal override RibbonMeshData Build()
	{
		var set = facts.Wind.Get(kind);
		var wind = month <= 0 ? set.Annual
			: month <= set.MonthCount ? set.Monthly[month - 1] : null;
		if (wind == null || wind.Length != CellDirs.Length) return null;
		Land = new bool[CellDirs.Length];
		_strength = new float[CellDirs.Length];
		var directions = new Vector3[CellDirs.Length];
		for (int i = 0; i < wind.Length; i++)
		{
			if ((i & 2047) == 0) Cancellation.ThrowIfCancellationRequested();
			float len = wind[i].Length();
			// 几何方向仍取物理风矢；速度/颜色用显示风速（与底色同一个取数口）。
			_strength[i] = Mathf.Clamp(set.SpeedAt(month, i), 0f, 1f);
			if (len > 1e-4f) directions[i] = wind[i] / len;
		}

		BuildField(directions, _strength);
		return BuildMesh(BuildLines());
	}
}
