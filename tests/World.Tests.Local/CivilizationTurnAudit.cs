using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using World.Data;
using World.Data.Civilization;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

/// <summary>固定种子的回合推进对照。建图、初始化和采样校验不计入耗时。</summary>
internal static class CivilizationTurnAudit
{
	internal static void Run()
	{
		var region = new Ball(1, PlanetGeometry.ProductionRadius);
		var facts = StaticWorldGenerator.Generate(region, new WorldSpec { Seed = 42 }).Facts;
		var capacity = SettlementCapacityField.Build(region, facts.FinalLand, facts.BiomeByCell,
			facts.TemperatureC, facts.PrecipitationMm, facts.FinalDistToCoast, facts.SpatialIndex.NearestRiverDistHops);
		Measure("res1-static", region, capacity);
		var dense = new Ball(2, PlanetGeometry.ProductionRadius);
		var uniform = new float[dense.CellIds.Length];
		Array.Fill(uniform, 180f);
		Measure("res2-uniform", dense, uniform);
	}

	static void Measure(string scenario, Ball ball, float[] capacity)
	{
		var times = new double[5];
		string reference = null;
		CivilizationSnapshot snapshot = null;
		int[] turns = [1, 50, 100, 200, 500, 1000, 2000];
		for (int run = -1; run < times.Length; run++)
		{
			using var samples = new MemoryStream();
			using var writer = new BinaryWriter(samples);
			var simulation = new CivilizationSimulation(ball, capacity, CivilizationRules.Default, 42);
			var watch = new Stopwatch();
			foreach (int turn in turns)
			{
				watch.Start();
				while (simulation.Turn < turn) simulation.AdvanceTurn();
				watch.Stop();
				snapshot = simulation.Capture();
				writer.Write(snapshot.Turn);
				writer.Write(snapshot.Villages.Count);
				foreach (var village in snapshot.Villages)
				{
					writer.Write(village.CellId);
					writer.Write(village.Population);
				}
			}
			string digest = Convert.ToHexString(SHA256.HashData(samples.ToArray()));
			reference ??= digest;
			if (reference != digest) throw new InvalidOperationException("同种子回合结果发生变化。");
			if (run >= 0) times[run] = watch.Elapsed.TotalMilliseconds;
		}
		Array.Sort(times);
		Console.WriteLine($"{scenario} turns={snapshot.Turn} villages={snapshot.Villages.Count} " +
			$"population={snapshot.TotalPopulation} median-ms={times[times.Length / 2]:F3} digest={reference}");
	}
}
