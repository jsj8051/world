using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Render;

namespace World.Tests;

/// <summary>固定生产世界的河网形态诊断；分别测量真实坡面与填洼区的长直水路。</summary>
internal static class RiverNetworkAudit
{
	internal static void Run(int resolution, int seed, string output)
	{
		CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
		Directory.CreateDirectory(output);
		var spec = new WorldSpec { Seed = seed, Layout = ContinentLayout.Earthlike };
		var facts = MapSamples.Generate(resolution, spec).Facts;
		var (_, terrain) = MapSamples.BaseSurface(facts.Ball, spec);
		var rivers = facts.Rivers;

		// 新地图的填洼诊断只在导出时生成，审查实际写入的列。
		var fill = GeographySnapshotCapture.Capture(facts, Guid.NewGuid(), "River audit", "", DateTimeOffset.UtcNow, "audit")
			.Hydrology.Rivers.Routing.FillDepthM;
		var grades = RiverDisplayHierarchy.Build(facts);
		var report = new
		{
			Morphology = Measure(facts.Ball, facts.HeightM, rivers.Downstream, rivers.IsRiver, fill),
			Grades = Enumerable.Range(0, 4).Select(grade =>
				new { Grade = grade, Cells = Enumerable.Range(0, grades.Length).Count(i => rivers.IsRiver[i] && grades[i] == grade) }),
			Initial = MeasureTerrain(facts.Ball, terrain.HeightM.ToArray())
		};
		File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report,
			new JsonSerializerOptions { WriteIndented = true }));
		using var csv = new StreamWriter(Path.Combine(output, "cells.csv"));
		csv.WriteLine("x,y,z,height,downstream,river,fill,discharge,grade");
		for (int cell = 0; cell < facts.HeightM.Length; cell++)
		{
			Vector3 p = facts.Ball.CellDirs[cell];
			csv.WriteLine($"{p.X:R},{p.Y:R},{p.Z:R},{facts.HeightM[cell]:R},{rivers.Downstream[cell]},"
				+ $"{(rivers.IsRiver[cell] ? 1 : 0)},{fill[cell]:R},{rivers.DischargeM3s(cell):R},"
				+ $"{grades[cell]}");
		}
		Console.WriteLine(JsonSerializer.Serialize(report));
	}

	static object MeasureTerrain(Ball ball, float[] heights)
	{
		var spill = BasinSpillSurface.Build(ball, heights, 0);
		var flow = new HydrologyFlowTopology(ball, spill, 0);
		var depth = spill.Zip(heights, (level, height) => level - height).ToArray();
		return Measure(ball, heights, flow.Downstream, heights.Select(h => h > 0).ToArray(), depth);
	}

	static object Measure(Ball ball, IReadOnlyList<float> height, IReadOnlyList<int> downstream, IReadOnlyList<bool> mapped, IReadOnlyList<float> fill)
	{
		int edges = 0, straight = 0, longRuns = 0, filledLongRuns = 0;
		var lengths = new List<int>();
		for (int cell = 0; cell < height.Count; cell++)
		{
			int next = downstream[cell];
			if (!mapped[cell] || next < 0) continue;
			edges++;
			int steps = 1, previous = cell, current = next;
			bool filled = fill[cell] > .01f;
			while (steps < 100 && downstream[current] is int target && target >= 0 && mapped[current])
			{
				Vector3 p = ball.CellDirs[current];
				Vector3 incoming = (p - ball.CellDirs[previous]);
				incoming = (incoming - p * incoming.Dot(p)).Normalized();
				Vector3 outgoing = ball.CellDirs[target] - p;
				outgoing = (outgoing - p * outgoing.Dot(p)).Normalized();
				if (incoming.Dot(outgoing) < .985f) break;
				filled |= fill[current] > .01f;
				previous = current;
				current = target;
				steps++;
			}
			if (steps >= 2) straight++;
			if (steps >= 8) { longRuns++; if (filled) filledLongRuns++; }
			lengths.Add(steps);
		}
		lengths.Sort();
		return new { Cells = height.Count, MappedEdges = edges, StraightPairs = straight,
			LongStraightStarts = longRuns, FilledLongStraightStarts = filledLongRuns,
			LongestStraightEdges = lengths.Count > 0 ? lengths[^1] : 0,
			StraightLengthP95 = lengths.Count > 0 ? lengths[(int)(.95 * (lengths.Count - 1))] : 0,
			HighlandCells = height.Count(h => h >= 1500), FilledMappedCells =
				Enumerable.Range(0, height.Count).Count(i => mapped[i] && fill[i] > .01f) };
	}
}
