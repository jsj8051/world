using System;
using System.Collections.Generic;
using Godot;
using World.Utils;

namespace World.Render;

// 河流表现样条（纯表现层，非水文）：H3 负责"河流在哪里"，本类只决定"看起来怎么连续"，
// 只读 RiverGeometry 的锚点，绝不修改它们，也绝不回写任何水文事实。
//
// 采用 Centripetal Catmull-Rom：样条穿过每个锚点（Spline(Pi) = Pi 精确成立），不是最小二乘拟合
// 也不是 B 样条近似。选 centripetal（α=0.5）而非 uniform：H3 路径点距"长段→短段→急弯→长段"非均匀，
// uniform CR 在这种点距下会过冲 / 打环。球面处理：在 R³ 里算，再 normalize 回单位球
// （normalize 在锚点处是恒等映射）。
// 最大偏移护栏：采样点相对弦 P1→P2 的偏移夹在 锚点间距 × MaxDeviationRatio 内——平滑只去锯齿，不重新规划河道。
public static class RiverPresentationSpline
{
	static readonly SphericalFbmNoise BendField = new(0x52A19, 112f, 2);

	/// <summary>最大视觉偏移 / 相邻锚点间距。0.15 ⇒ 平滑幅度永远小于格距的 15%。</summary>
	public const float MaxDeviationRatio = 0.15f;

	/// <summary>Centripetal Catmull-Rom 的 α（0.5 = centripetal；0 = uniform，会过冲）。</summary>
	public const float Alpha = 0.5f;

	/// <summary>每段保留足够的采样点绘制河弯，急弯额外加密。</summary>
	public const int MaxSamplesPerEdge = 12;

	/// <summary>采样密度参考曲率：转过这个角度 ⇒ 加密 1 段（π/12 = 15°）。</summary>
	public const float CurveRefRad = MathF.PI / 12f;

	/// <summary>
	/// 把一条 chain 的锚点变成连续采样路径。
	/// </summary>
	/// <param name="anchors">锚点（单位球方向，来自 RiverGeometry；只读）</param>
	/// <param name="pts">输出：采样后的单位球方向点（首 = anchors[0]，尾 = anchors[^1]）</param>
	/// <param name="segOf">输出：每个采样点所属的锚点段下标（用于查该段的符号宽度档位）</param>
	internal static void Sample(IReadOnlyList<Vector3> anchors, Vector3? before, Vector3? after,
		out Vector3[] pts, out int[] segOf)
	{
		if (anchors == null || anchors.Count == 0)
		{
			pts = Array.Empty<Vector3>();
			segOf = Array.Empty<int>();
			return;
		}
		if (anchors.Count == 1)
		{
			pts = new[] { anchors[0] };
			segOf = new[] { 0 };
			return;
		}

		int m = anchors.Count;
		int count = 1;
		Span<int> steps = m <= 256 ? stackalloc int[m - 1] : new int[m - 1];
		for (int j = 0; j < steps.Length; j++)
		{
			steps[j] = SampleCount(anchors, j, before, after);
			count += steps[j];
		}
		pts = new Vector3[count];
		segOf = new int[count];
		pts[0] = anchors[0];
		int cursor = 1;
		Vector3 startSlope = LateralSlope(before ?? anchors[0] + (anchors[0] - anchors[1]), anchors[0], anchors[1]);

		for (int j = 0; j + 1 < m; j++)
		{
			// 端点用反射虚拟控制点（标准 Catmull-Rom 端点处理），而不是重复端点：
			// 重复端点会让节点步长退化——实测 t2 + 1e-9 在 float32 下被舍入成 t2 本身
			// ⇒ t3 - t2 == 0 ⇒ 除零得 ±∞ ⇒ (p3-p2) * ∞ = 0 × ∞ = NaN（整段采样点全变 NaN）。
			var p1 = anchors[j];
			var p2 = anchors[j + 1];
			var p0 = j > 0 ? anchors[j - 1] : before ?? p1 + (p1 - p2);
			var p3 = j + 2 < m ? anchors[j + 2] : after ?? p2 + (p2 - p1);

			int n = steps[j];
			float length = p1.DistanceTo(p2);
			float maxDev = MaxDeviationRatio * length;
			// 相邻段在同一个锚点共用切向偏移。弯曲由球面位置决定，不再每格重复一次波形。
			Vector3 side = p1.Cross(p2).Normalized();
			Vector3 endSlope = LateralSlope(p1, p2, p3);
			float bend = 0.065f * Math.Clamp(2f * BendField.Sample(p1 + p2), -1, 1);

			for (int s = 1; s <= n; s++)
			{
				float t = s / (float)n;
				var q = Centripetal(p0, p1, p2, p3, t);
				if (!IsFinite(q)) q = p1 + (p2 - p1) * t;      // 数值兜底：退回弦上线性插值
				float envelope = t * (1 - t);
				Vector3 turn = ((1 - t) * startSlope - t * endSlope) * envelope;
				q = (q + (turn + side * (16 * envelope * envelope * bend)) * length).Normalized();
				q = ClampDeviation(q, p1, p2, t, maxDev);
				pts[cursor] = IsFinite(q) ? q : (p1 + (p2 - p1) * t).Normalized();
				segOf[cursor++] = j;
			}
			startSlope = endSlope;
		}
	}

	static Vector3 LateralSlope(Vector3 before, Vector3 point, Vector3 after)
	{
		Vector3 lateral = point.Cross(after - before).Normalized();
		return lateral * (0.27f * Math.Clamp(2 * BendField.Sample(point), -1, 1));
	}

	/// <summary>直线用 5 段，汇流点与内部弯道按同一转角加密到 <see cref="MaxSamplesPerEdge"/>。
	/// 曲率代理 = 该段两端锚点处的转角。</summary>
	static int SampleCount(IReadOnlyList<Vector3> anchors, int seg, Vector3? before, Vector3? after)
	{
		float start = seg == 0 && before.HasValue
			? Turn(before.Value, anchors[0], anchors[1]) : TurnAt(anchors, seg);
		float end = seg == anchors.Count - 2 && after.HasValue
			? Turn(anchors[seg], anchors[seg + 1], after.Value) : TurnAt(anchors, seg + 1);
		float turn = Math.Max(start, end);
		int n = 5 + (int)MathF.Round(turn / CurveRefRad);
		return Math.Clamp(n, 1, MaxSamplesPerEdge);
	}

	/// <summary>锚点 k 处的转角（该点前后两段方向的夹角；端点 = 0）。</summary>
	public static float TurnAt(IReadOnlyList<Vector3> anchors, int k)
	{
		if (k <= 0 || k >= anchors.Count - 1) return 0f;
		return Turn(anchors[k - 1], anchors[k], anchors[k + 1]);
	}

	static float Turn(Vector3 before, Vector3 point, Vector3 after)
	{
		var a = (point - before).Normalized();
		var b = (after - point).Normalized();
		return MathF.Acos(Math.Clamp(a.Dot(b), -1f, 1f));
	}

	/// <summary>
	/// Centripetal Catmull-Rom（Barry–Goldman 金字塔形式），t ∈ [0,1] 插值 P1→P2。
	/// t=0 / t=1 精确等于 P1 / P2（样条穿过锚点，不是拟合）。
	/// </summary>
	public static Vector3 Centripetal(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
	{
		float d01 = KnotStep(p0, p1);
		float d12 = KnotStep(p1, p2);
		float d23 = KnotStep(p2, p3);

		float t0 = 0f, t1 = t0 + d01, t2 = t1 + d12, t3 = t2 + d23;
		// 节点必须严格递增：float32 下小的步长会被大的 t 吞掉（0.168 + 1e-9 == 0.168）
		// ⇒ 一旦出现零区间，分母为 0 ⇒ ±∞ ⇒ 0×∞ = NaN。这里直接退回弦上线性插值。
		if (!(t1 > t0) || !(t2 > t1) || !(t3 > t2)) return p1 + (p2 - p1) * t;

		float tt = t1 + (t2 - t1) * t;

		var a1 = Lerp(p0, p1, (tt - t0) / (t1 - t0));
		var a2 = Lerp(p1, p2, (tt - t1) / (t2 - t1));
		var a3 = Lerp(p2, p3, (tt - t2) / (t3 - t2));
		var b1 = Lerp(a1, a2, (tt - t0) / (t2 - t0));
		var b2 = Lerp(a2, a3, (tt - t1) / (t3 - t1));
		return Lerp(b1, b2, (tt - t1) / (t2 - t1));
	}

	static float KnotStep(Vector3 a, Vector3 b)
	{
		// 下限取在距离上（1e-6）而不是幂之后：Pow(1e-6, 0.5) = 1e-3，
		// 相对典型节点 t≈0.17 仍高于 float32 分辨率（~1.2e-8）⇒ 不会被舍掉。
		float d = MathF.Max(a.DistanceTo(b), 1e-6f);
		return MathF.Pow(d, Alpha);
	}

	static bool IsFinite(Vector3 v) =>
		float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

	/// <summary>把采样点相对弦 P1→P2 的偏移夹到 maxDev 内：平滑只去锯齿，不重新规划河道；
	/// 锚点处偏移恒为 0 ⇒ 不破坏"穿过锚点"。</summary>
	public static Vector3 ClampDeviation(Vector3 q, Vector3 p1, Vector3 p2, float t, float maxDev)
	{
		var chord = (p1 + (p2 - p1) * t).Normalized();
		var d = q - chord;
		float len = d.Length();
		if (len <= maxDev || len < 1e-12f) return q;
		return (chord + d * (maxDev / len)).Normalized();
	}

	static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
}
