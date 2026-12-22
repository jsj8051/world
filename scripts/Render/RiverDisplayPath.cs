using System;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>按流向补齐入水的最后一段，保存球面位置和锚点对应关系，供不同月份共用。</summary>
internal sealed class RiverDisplayPath
{
	internal readonly ReadOnlyRow<int> Cells;
	internal readonly Vector3[] Points;
	internal readonly Vector3[] Sides;
	internal readonly int[] Segments;
	internal readonly float[] Fractions;
	internal readonly float[] Water;
	internal readonly bool MainStem;

	internal RiverDisplayPath(WorldFacts facts, ReadOnlyRow<int> chain)
	{
		Cells = ExtendMouth(facts, chain);
		var anchors = new Vector3[Cells.Length];
		for (int k = 0; k < anchors.Length; k++)
		{
			anchors[k] = ValleyAnchor(facts, Cells[k]);
			int kind = facts.RiverTopology.NodeKind[Cells[k]];
			if (kind is (int)RiverGraph.RiverNodeKind.Trunk or (int)RiverGraph.RiverNodeKind.Outlet)
				MainStem = true;
		}

		// 河线在汇流点分段绘制，借用上下游方向决定切线，不把相邻河段重复加入网格。
		Vector3? before = MainInflow(facts, Cells[0]);
		int last = Cells[^1];
		int next = facts.Rivers.Downstream[last];
		Vector3? after = facts.RiverTopology.UpstreamCount[last] >= 2 && next >= 0 &&
			(facts.RiverTopology.DownstreamRiver[last] >= 0 || facts.Surface[next].IsWater)
			? ValleyAnchor(facts, next) : null;
		RiverPresentationSpline.Sample(anchors, before, after, out Points, out Segments);
		Fractions = new float[Points.Length];
		Water = new float[Points.Length];
		Sides = new Vector3[Points.Length];
		if (Points.Length < 2) return;
		for (int i = 0; i < Points.Length; i++)
		{
			int start = Segments[i];
			int end = start + 1;
			float length = anchors[start].DistanceTo(anchors[end]);
			float t = length > 0 ? Math.Clamp(Points[i].DistanceTo(anchors[start]) / length, 0, 1) : 0;
			Fractions[i] = t;
			Water[i] = Mathf.Lerp(facts.Surface[Cells[start]].IsWater ? 1f : 0f,
				facts.Surface[Cells[end]].IsWater ? 1f : 0f, t);
			Sides[i] = SphericalRibbon.SideAt(Points, i, out bool degenerate);
			if (degenerate)
			{
				var axis = Math.Abs(Points[i].Y) < 0.9f ? Vector3.Up : Vector3.Right;
				Sides[i] = Points[i].Cross(axis).Normalized();
			}
		}
	}

	// 汇流处两段样条读取同一组控制点，借用邻段切线时也应用相同的低地平滑。
	static Vector3 ValleyAnchor(WorldFacts facts, int cell)
	{
		var dirs = facts.Ball.CellDirs;
		var graph = facts.RiverTopology;
		int next = graph.DownstreamRiver[cell];
		if (graph.UpstreamCount[cell] != 1 || next < 0
			|| facts.FinalDistToCoast[cell] <= 1) return dirs[cell];

		int previous = graph.MainInflow[cell];
		Vector3 a = dirs[previous], b = dirs[cell], c = dirs[next];
		float fall = facts.HeightM[previous] - facts.HeightM[next];
		float weight = 0.44f * (1 - Math.Clamp(fall / 150f, 0, 1));
		var offset = ((a + c).Normalized() - b) * weight;
		return (b + offset.LimitLength(0.19f * Math.Min(a.DistanceTo(b), b.DistanceTo(c)))).Normalized();
	}

	// 跨汇流点采样时沿用河网给出的主入流。
	static Vector3? MainInflow(WorldFacts facts, int cell)
	{
		if (facts.RiverTopology.UpstreamCount[cell] < 2) return null;
		int upstream = facts.RiverTopology.MainInflow[cell];
		return upstream < 0 ? null : ValleyAnchor(facts, upstream);
	}

	// 河网在最后的河流格截止。仅当本格的真实下游即水面时才延长，绝不跨越干地连接最近海岸。
	// 多条支流在出口格交汇时，该格还会单独作为一条链的起点，末段由它独占。
	internal static ReadOnlyRow<int> ExtendMouth(WorldFacts facts, ReadOnlyRow<int> chain)
	{
		int last = chain[^1];
		var graph = facts.RiverTopology;
		if (graph.NodeKind[last] != (int)RiverGraph.RiverNodeKind.Outlet ||
			(chain.Length > 1 && graph.UpstreamCount[last] > 1) ||
			facts.Surface[last].IsWater) return chain;
		int water = facts.Rivers.Downstream[last];
		if (water < 0 || !facts.Surface[water].IsWater) return chain;
		int[] extended = new int[chain.Length + 1];
		chain.AsSpan().CopyTo(extended);
		extended[^1] = water;
		return new ReadOnlyRow<int>(extended);
	}
}
