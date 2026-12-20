using System;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>按流向补齐入水的最后一段，保存球面位置和锚点对应关系，供不同月份共用。</summary>
internal sealed class RiverDisplayPath
{
	internal readonly int[] Cells;
	internal readonly Vector3[] Points;
	internal readonly Vector3[] Sides;
	internal readonly int[] Segments;
	internal readonly float[] Fractions;
	internal readonly float[] Water;
	internal readonly bool MainStem;

	internal RiverDisplayPath(WorldFacts facts, int[] chain)
	{
		Cells = ExtendMouth(facts, chain);
		var anchors = new Vector3[Cells.Length];
		for (int k = 0; k < anchors.Length; k++)
		{
			anchors[k] = facts.Ball.CellDirs[Cells[k]];
			int kind = facts.RiverTopology.NodeKind[Cells[k]];
			if (kind is (int)RiverGraph.RiverNodeKind.Trunk or (int)RiverGraph.RiverNodeKind.Outlet)
				MainStem = true;
		}

		RiverPresentationSpline.Sample(anchors, out Points, out Segments);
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
			Water[i] = Mathf.Lerp(facts.BiomeByCell[Cells[start]].HasValue ? 0f : 1f,
				facts.BiomeByCell[Cells[end]].HasValue ? 0f : 1f, t);
			Sides[i] = SphericalRibbon.SideAt(Points, i, out bool degenerate);
			if (degenerate)
			{
				var axis = Math.Abs(Points[i].Y) < 0.9f ? Vector3.Up : Vector3.Right;
				Sides[i] = Points[i].Cross(axis).Normalized();
			}
		}
	}

	// 河网在最后的河流格截止。仅当本格的真实下游即水面时才延长，绝不跨越干地连接最近海岸。
	// 多条支流在出口格交汇时，该格还会单独作为一条链的起点，末段由它独占。
	internal static int[] ExtendMouth(WorldFacts facts, int[] chain)
	{
		int last = chain[^1];
		var graph = facts.RiverTopology;
		if (graph.NodeKind[last] != (int)RiverGraph.RiverNodeKind.Outlet ||
			(chain.Length > 1 && graph.UpstreamCount[last] > 1) ||
			!facts.BiomeByCell[last].HasValue) return chain;
		int water = facts.Rivers.Downstream[last];
		if (water < 0 || facts.BiomeByCell[water].HasValue) return chain;
		int[] extended = new int[chain.Length + 1];
		chain.CopyTo(extended, 0);
		extended[^1] = water;
		return extended;
	}
}
