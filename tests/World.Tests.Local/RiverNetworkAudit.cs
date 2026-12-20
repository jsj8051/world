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
		var simulation = new WorldGenSimulation(resolution, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var candidate = generation.PrepareNext(default);
		var facts = candidate.Presentation.Facts;
		var rivers = facts.Rivers;
		var transported = candidate.Round.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var grades = RiverDisplayHierarchy.Build(rivers);
		var report = new { Morphology = Measure(facts.Ball, facts.HeightM, rivers.Downstream, rivers.IsRiver,
			rivers.Routing.FillDepthM), Grades = Enumerable.Range(0, 4).Select(grade =>
			new { Grade = grade, Cells = Enumerable.Range(0, grades.Length).Count(i => rivers.IsRiver[i] && grades[i] == grade) }),
			LongRunOrigins = LongRunOrigins(facts.Ball, rivers, transported),
			Initial = MeasureTerrain(facts.Ball, terrain.HeightM) };
		File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report,
			new JsonSerializerOptions { WriteIndented = true }));
		using var csv = new StreamWriter(Path.Combine(output, "cells.csv"));
		csv.WriteLine("x,y,z,height,downstream,river,fill,discharge,grade,contact,sampled");
		for (int cell = 0; cell < facts.HeightM.Length; cell++)
		{
			Vector3 p = facts.Ball.CellDirs[cell];
			csv.WriteLine($"{p.X:R},{p.Y:R},{p.Z:R},{facts.HeightM[cell]:R},{rivers.Downstream[cell]},"
				+ $"{(rivers.IsRiver[cell] ? 1 : 0)},{rivers.Routing.FillDepthM[cell]:R},{rivers.DischargeM3s(cell):R},"
				+ $"{grades[cell]},{transported.Contacts[cell]},{transported.SampledCells[cell]}");
		}
		Console.WriteLine(JsonSerializer.Serialize(report));
	}

	static object MeasureTerrain(Ball ball, float[] heights)
	{
		var surface = new HydrologyRoutingSurface();
		surface.Generate(ball, heights, 0);
		var flow = new H3Hydrology();
		flow.Generate(ball, surface.RoutingHeightM, 0);
		return Measure(ball, heights, flow.Downstream, heights.Select(h => h > 0).ToArray(), surface.FillDepthM);
	}

	static object LongRunOrigins(Ball ball, RiverNetwork rivers, SculptingSurfaceTransportModule.Result transported)
	{
		var origins = new Dictionary<string, int>();
		for (int cell = 0; cell < rivers.IsRiver.Length; cell++)
		{
			if (!rivers.IsRiver[cell]) continue;
			int previous = cell, current = rivers.Downstream[cell], steps = 1;
			if (current < 0) continue;
			while (steps < 8 && rivers.Downstream[current] is int target && target >= 0 && rivers.IsRiver[current])
			{
				Vector3 p = ball.CellDirs[current];
				Vector3 a = p - ball.CellDirs[previous], b = ball.CellDirs[target] - p;
				if ((a - p * a.Dot(p)).Normalized().Dot((b - p * b.Dot(p)).Normalized()) < .985f) break;
				previous = current; current = target; steps++;
			}
			if (steps < 8) continue;
			string key = transported.SampledCells[cell] < 0 ? "NewSurface:" + transported.Contacts[cell]
				: "Transported:" + transported.Contacts[cell];
			origins[key] = origins.GetValueOrDefault(key) + 1;
		}
		return origins;
	}

	internal static object Measure(Ball ball, float[] height, int[] downstream, bool[] mapped, float[] fill)
	{
		int edges = 0, straight = 0, longRuns = 0, filledLongRuns = 0;
		var lengths = new List<int>();
		for (int cell = 0; cell < height.Length; cell++)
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
		return new { Cells = height.Length, MappedEdges = edges, StraightPairs = straight,
			LongStraightStarts = longRuns, FilledLongStraightStarts = filledLongRuns,
			LongestStraightEdges = lengths.Count > 0 ? lengths[^1] : 0,
			StraightLengthP95 = lengths.Count > 0 ? lengths[(int)(.95 * (lengths.Count - 1))] : 0,
			HighlandCells = height.Count(h => h >= 1500), FilledMappedCells =
				Enumerable.Range(0, height.Length).Count(i => mapped[i] && fill[i] > .01f) };
	}
}
