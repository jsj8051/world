using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>按世界快照构建一次河道网格及其锚点表。样条采样数据在打包后释放。</summary>
internal sealed record RiverLineGeometry(RibbonMeshData[] Surfaces, RiverStyleTable Styles)
{
	internal static RiverLineGeometry Build(WorldFacts facts, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		var grades = RiverDisplayHierarchy.Build(facts);
		var chains = facts.RiverLines.LineCells.Where(line => line.Length > 0 && grades[line[0]] >= 0).ToArray();
		var paths = new RiverDisplayPath[chains.Length];
		var options = BackgroundParallelism.Options(token);
		Parallel.For(0, chains.Length, options, i => paths[i] = new RiverDisplayPath(facts, chains[i]));
		var builder = new RibbonMeshBuilder();
		var anchors = new List<RiverStyleAnchor>();
		float radius = facts.Ball.Radius;

		// 支流先绘制。相邻锚点在纹理里连续存放，跨上传批次也沿用同一对下标。
		foreach (var path in paths.OrderBy(path => path.MainStem))
		{
			token.ThrowIfCancellationRequested();
			if (path.Points.Length < 2) continue;
			int first = anchors.Count;
			for (int i = 0; i < path.Cells.Length; i++)
			{
				int cell = path.Cells[i];
				if (i > 0 && facts.Surface[cell].IsWater) cell = path.Cells[i - 1];
				anchors.Add(new RiverStyleAnchor(cell, RiverDisplayHierarchy.Classify(facts.Rivers.DischargeM3s(cell))));
			}
			builder.AddStrip(path.Points.Length, i =>
			{
				int start = first + path.Segments[i];
				float t = path.Fractions[i];
				float grade = grades[path.Cells[0]] / 3f;
				return new RibbonSample(path.Points[i] * radius, path.Sides[i], path.Water[i],
					new Vector2(start, t), new Color(path.MainStem ? 1f : 0f, 0f, 0f, grade));
			});
		}

		var dirs = facts.Ball.CellDirs;
		foreach (int outlet in facts.RiverTopology.Outlets)
		{
			token.ThrowIfCancellationRequested();
			if (outlet < 0 || outlet >= dirs.Length || grades[outlet] < 0) continue;
			int next = facts.Rivers.Downstream[outlet];
			if (next >= 0 && facts.Surface[next].IsWater) continue;
			int index = anchors.Count;
			anchors.Add(new RiverStyleAnchor(outlet, grades[outlet], Mouth: true));
			builder.AddPoint(new RibbonSample(dirs[outlet] * radius, dirs[outlet], 0f,
				new Vector2(index, 0f), new Color(0f, 0f, 0f, grades[outlet] / 3f)));
		}
		return new RiverLineGeometry(builder.Finish(), new RiverStyleTable(facts, anchors.ToArray()));
	}
}
