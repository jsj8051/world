using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using World.Logic;

namespace World.Render;

/// <summary>按洋流冷热分色，合并相邻的重复流线。</summary>
internal sealed class CurrentLineBuilder(WorldFacts facts, CancellationToken token) : FlowLineBuilder(facts.Ball, token)
{
	const float MergeRadiusCells = 1.0f;   // 近似同路线的合并半径（格距倍数）
	const float MergeOverlap = 0.55f;      // 重叠超过此占比的整条丢弃

	protected override int SeedCount => 5500;
	protected override float MinSpeedMul => 0.45f;
	protected override float FilledSpeed => 0.10f;
	protected override float MinSeedSpeed => 0.32f;

	protected override bool PrepareField()
	{
		if (facts.OceanCurrentDirection?.Length != CellDirs.Length) return false;
		Land = facts.FinalLand;
		BuildField(facts.OceanCurrentDirection, facts.OceanCurrentStrength);
		return true;
	}

	protected override Func<FlowPoint, FlowStyle> CaptureStyle()
	{
		var warmth = facts.OceanCurrentWarmth;
		var strength = facts.OceanCurrentStrength;
		return point => StyleAt(warmth[point.Cell], strength[point.Cell]);
	}

	// 冷暖值以零为中心，赤道附近和纬向流接近中性。强度直接使用世界快照，避免积分速度的下限抬高弱流密度。
	internal static FlowStyle StyleAt(float warmth, float strength)
	{
		var neutral = new Color(0.70f, 0.78f, 0.82f);
		var extreme = warmth < 0f ? new Color(0.025f, 0.26f, 1f) : new Color(1f, 0.065f, 0.025f);
		var tint = neutral.Lerp(extreme, MathF.Sqrt(Math.Clamp(MathF.Abs(warmth), 0f, 1f)));
		float intensity = Math.Clamp(strength, 0f, 1f);
		return new FlowStyle(tint, 1.8f + intensity, MathF.Sqrt(intensity));
	}

	/// <summary>
	/// 合并近似同路线的流线：先按长度降序，再对每条线的采样点查"已被保留线的点是否在
	/// <see cref="MergeRadiusCells"/> 格内"；重叠超过 <see cref="MergeOverlap"/> 的整条丢弃。
	/// 只保留长线即可保住主干；被丢弃的是同一条支流上的重复光带。
	/// </summary>
	protected override List<FlowLine> SelectLines(List<FlowLine> lines)
	{
		if (lines.Count < 2) return lines;

		lines.Sort(static (a, b) => b.Points.Length.CompareTo(a.Points.Length));
		var kept = new List<FlowLine>(lines.Count);
		// 每格一个索引链表，0 为空。仅将通过筛选的流线加入，避免为每格创建列表。
		int capacity = 0;
		foreach (var line in lines) capacity += line.Points.Length;
		var heads = new int[CellDirs.Length];
		var entries = new (Vector3 Position, int Next)[capacity];
		int used = 0;
		float cosLimit = Mathf.Cos(GridArc * MergeRadiusCells);

		foreach (var line in lines)
		{
			Cancellation.ThrowIfCancellationRequested();
			int near = 0;
			float threshold = line.Points.Length * MergeOverlap;
			foreach (var point in line.Points)
				if (HasNearbyPoint(point) && ++near > threshold) break;
			if (near > threshold) continue;

			kept.Add(line);
			foreach (var point in line.Points)
			{
				entries[used] = (point.Position, heads[point.Cell]);
				heads[point.Cell] = ++used;
			}
		}
		return kept;

		bool HasNearbyPoint(FlowPoint point)
		{
			if (ContainsNear(point.Cell, point.Position)) return true;
			foreach (int nb in Neighbors[point.Cell])
				if (ContainsNear(nb, point.Position)) return true;
			return false;
		}

		bool ContainsNear(int cell, Vector3 position)
		{
			for (int index = heads[cell]; index != 0; index = entries[index - 1].Next)
				if (position.Dot(entries[index - 1].Position) > cosLimit) return true;
			return false;
		}
	}
}
