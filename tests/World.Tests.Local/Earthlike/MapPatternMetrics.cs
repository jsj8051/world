using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using World.Data;
using World.Logic;
using World.Render;
using World.Utils;

namespace World.Tests;

/// <summary>比较固定纬带与低地干湿分区的关系，并测量实际河流样条跨汇流点的方向变化。</summary>
internal static class MapPatternMetrics
{
	internal const string Columns = "lowlandRainLatitudePct,dryLatitudePct,dryEdges,lowlandEdges,joinCount,joinTurnMedianDeg,joinTurnP90Deg";

	// 面积加权的纬带间方差占总方差的比例，分别统计低地降水等级与干旱分布。
	sealed class LatitudeVariation
	{
		readonly double[] _areas = new double[36], _sums = new double[36];
		double _squares;
		internal void Add(float latitude, double area, float value)
		{
			int band = Math.Clamp((int)((90 + latitude) / 5), 0, 35);
			_areas[band] += area;
			_sums[band] += area * value;
			_squares += area * value * value;
		}

		internal double ExplainedPercent()
		{
			double center = Math.Pow(_sums.Sum(), 2) / _areas.Sum();
			double between = 0;
			for (int b = 0; b < _areas.Length; b++)
				if (_areas[b] > 0) between += _sums[b] * _sums[b] / _areas[b];
			return _squares <= center ? 0 : 100 * (between - center) / (_squares - center);
		}
	}

	internal static string Lowlands(WorldFacts facts)
	{
		var rain = new LatitudeVariation();
		var dry = new LatitudeVariation();
		int changes = 0, edges = 0;
		bool Eligible(int i) => facts.EnvironmentByCell[i].Koppen.HasValue && facts.HeightM[i] - facts.SeaLevelM < 900;
		bool Arid(int i) => facts.EnvironmentByCell[i].Koppen is BiomeType.HotSteppe or BiomeType.ColdSteppe
			or BiomeType.HotDesert or BiomeType.ColdDesertKoppen;

		for (int i = 0; i < facts.HeightM.Length; i++)
		{
			if (!Eligible(i)) continue;
			float latitude = facts.Ball.Geo.LatDeg[i];
			double area = facts.Ball.ExactCellAreasKm2[i];
			rain.Add(latitude, area, (int)facts.EnvironmentByCell[i].Rainfall);
			dry.Add(latitude, area, Arid(i) ? 1 : 0);
			foreach (int j in facts.Ball.CellNeighbors[i])
			{
				if (j >= i || !Eligible(j)) continue;
				edges++;
				if (Arid(i) != Arid(j)) changes++;
			}
		}
		return FormattableString.Invariant($"{rain.ExplainedPercent():F2},{dry.ExplainedPercent():F2},{changes},{edges}");
	}

	internal static string RiverTurns(WorldFacts facts, string path)
	{
		using var output = new BinaryWriter(File.Open(path, FileMode.CreateNew));
		var rivers = facts.Rivers;
		var graph = facts.RiverTopology;
		var incoming = new Dictionary<int, (double Flow, Vector3 Direction)>();
		var outgoing = new Dictionary<int, Vector3>();
		// 以河源或汇流点为起点，保留两点间低于显示门槛的实际流向格。
		for (int start = 0; start < rivers.Downstream.Length; start++)
		{
			if (!rivers.IsRiver[start] || graph.UpstreamCount[start] == 1) continue;
			var cells = new List<int> { start };
			int end = start;
			while (graph.DownstreamRiver[end] >= 0)
			{
				int target = graph.DownstreamRiver[end];
				do
				{
					end = rivers.Downstream[end];
					cells.Add(end);
				} while (end != target);
				if (graph.UpstreamCount[end] != 1) break;
			}
			var line = new RiverDisplayPath(facts, new ReadOnlyRow<int>(cells.ToArray()));
			var points = line.Points;
			if (points.Length < 2) continue;
			if (graph.UpstreamCount[start] >= 2)
				outgoing[start] = (points[1] - points[0]).Normalized();
			int last = line.Cells[^1];
			double flow = rivers.DischargeM3s(line.Cells[^2]);
			if (graph.UpstreamCount[last] >= 2 && (!incoming.TryGetValue(last, out var old) || old.Flow < flow))
				incoming[last] = (flow, (points[^1] - points[^2]).Normalized());
			if (flow < 500) continue;
			output.Write(points.Length);
			output.Write((float)flow);
			foreach (var p in points)
			{
				output.Write(p.X);
				output.Write(p.Y);
				output.Write(p.Z);
			}
		}

		var angles = new List<float>();
		foreach (var (cell, entry) in incoming)
			if (outgoing.TryGetValue(cell, out var exit))
				angles.Add(Mathf.RadToDeg(entry.Direction.AngleTo(exit)));
		angles.Sort();
		if (angles.Count == 0) return "0,0,0";
		return FormattableString.Invariant($"{angles.Count},{angles[angles.Count / 2]:F2},{angles[angles.Count * 9 / 10]:F2}");
	}
}
