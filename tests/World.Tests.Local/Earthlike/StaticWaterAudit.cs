using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using World.Data;
using World.Data.Maps;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

/// <summary>独立生成成品地图，与未下切地表逐格核对。可选择导出第一份地图包和制图数据。</summary>
internal static class StaticWaterAudit
{
	internal static void Run(int[] seeds, string exportDirectory, StaticTerrainStyle? landscape = null)
	{
		var style = landscape ?? StaticTerrainStyle.FixedCoast;
		var clock = Stopwatch.StartNew();
		var ball = new Ball(4, PlanetGeometry.ProductionRadius);
		Console.Error.WriteLine($"H3 res4 grid {clock.Elapsed.TotalSeconds:F3} s");
		const string waterColumns = "seed,seconds,carvedCells,meanCutM,maxCutM,raisedCells,maxRiseM,riverCells,oceanOutlets,lakeOutlets,dryOutlets,lakes,volumeKm3,maxDischargeM3s,originalPits,finalPits,lowRims";
		Console.WriteLine(waterColumns + (landscape.HasValue ? "," + LandscapeMetrics.Columns : ""));
		foreach (int seed in seeds)
		{
			var spec = new WorldSpec { Seed = seed, Layout = ContinentLayout.Earthlike };
			clock.Restart();
			var facts = StaticWorldGenerator.Generate(ball, spec, style: style).Facts;
			clock.Stop();
			var (plate, terrain) = StaticTerrainGenerator.Generate(ball, spec, style: style);
			var original = terrain.HeightM;
			if (style == StaticTerrainStyle.Regional)
			{
				var initial = TerrainManager.BuildBaseSurface(ball, spec, plate.Crust, plate.LandBaseDropM).HeightM;
				LandscapeMetrics.CheckShelf(facts, initial);
			}
			var drained = BasinDrainage.Shape(ball, original, facts.SeaLevelM);
			StaticWaterTests.CheckValleys(ball, drained, facts.HeightM, facts.SeaLevelM);
			for (int i = 0; i < original.Length; i++)
			{
				bool fixedHeight = original[i] <= facts.SeaLevelM || facts.FinalDistToCoast[i] == 1;
				Program.True(fixedHeight ? original[i] == facts.HeightM[i] : facts.HeightM[i] > facts.SeaLevelM,
					"河谷改变海陆、岸格高度或海底");
			}
			StaticWaterTests.CheckWater(facts);
			var density = landscape.HasValue ? LandscapeMetrics.Density(facts) : null;
			var water = Report(facts, original, seed, clock.Elapsed.TotalSeconds);
			Console.WriteLine(water + (density == null ? "" : "," + LandscapeMetrics.Measure(facts, density)));
			if (exportDirectory != null)
			{
				Export(facts, original, seed, exportDirectory, density, style);
				exportDirectory = null;
			}
		}
	}

	static string Report(WorldFacts facts, float[] original, int seed, double seconds)
	{
		var before = new HydrologyRoutingSurface();
		before.Generate(facts.Ball, original, facts.SeaLevelM);
		var after = facts.Rivers.Routing;
		var cuts = original.Zip(facts.HeightM, (a, b) => a - b).Where(depth => depth > 0).ToArray();
		var rises = original.Zip(facts.HeightM, (a, b) => b - a).Where(rise => rise > 0).ToArray();
		var lakes = facts.Lakes;
		var network = facts.WaterSystem;
		int Outlets(WaterTopology.BodyKind kind) => facts.RiverTopology.Outlets.Count(cell =>
			network.KindOf[network.Next[network.NodeOfRiverCell[cell]]] == (int)kind);
		int ocean = Outlets(WaterTopology.BodyKind.Ocean);
		int inland = Outlets(WaterTopology.BodyKind.Lake);
		int dry = Outlets(WaterTopology.BodyKind.EndorheicSink);
		Program.True(ocean + inland + dry == facts.RiverTopology.OutletCount, "样本有悬空河口");
		double peakFlow = Enumerable.Range(0, original.Length).Max(i => facts.Rivers.DischargeM3s(i));
		int lowRims = CountLowRims(facts);
		Program.True(lowRims == 0, $"种子 {seed} 存在湖面高于相邻干地的盆地");
		return FormattableString.Invariant(
			$"{seed},{seconds:F3},{cuts.Length},{cuts.DefaultIfEmpty().Average():F2},{cuts.DefaultIfEmpty().Max():F2},{rises.Length},{rises.DefaultIfEmpty().Max():F2},{facts.RiverTopology.RiverCellCount},{ocean},{inland},{dry},{lakes.LakeCount},{lakes.VolumeKm3.Sum():F1},{peakFlow:F1},{before.DepressionCount},{after.DepressionCount},{lowRims}");
	}

	internal static int CountLowRims(WorldFacts facts)
	{
		var lakes = facts.Lakes;
		return Enumerable.Range(0, facts.HeightM.Length).Where(i => LakeAt(facts, i) >= 0)
			.Where(i => facts.Ball.CellNeighbors[i].Any(j => LakeAt(facts, j) != LakeAt(facts, i)
				&& facts.HeightM[j] < lakes.SurfaceElevationM[LakeAt(facts, i)]))
			.Select(i => LakeAt(facts, i)).Distinct().Count();
	}

	static int LakeAt(WorldFacts facts, int cell)
	{
		int basin = facts.Lakes.DepressionIdOf[cell];
		int lake = basin < 0 ? -1 : facts.Lakes.LakeOfBasin[basin];
		return lake >= 0 && facts.HeightM[cell] < facts.Lakes.SurfaceElevationM[lake] ? lake : -1;
	}

	internal static void SaveAndVerify(WorldFacts facts, string path, string title)
	{
		var snapshot = GeographySnapshotCapture.Capture(facts, Guid.NewGuid(), title,
			"Earthlike · H3 res4 · 代表水文年", DateTimeOffset.UtcNow, "StaticWorldGenerator");
		MapPackageWriter.Write(snapshot, path);
		var read = ImportedWorldFactsFactory.Build(MapPackageReader.Read(path)).Facts;
		Program.True(read.HeightM.SequenceEqual(facts.HeightM) && read.BiomeByCell.SequenceEqual(facts.BiomeByCell)
			&& read.PrecipitationMonthlyMm.SelectMany(r => r).SequenceEqual(facts.PrecipitationMonthlyMm.SelectMany(r => r))
			&& read.TemperatureMonthlyC.SelectMany(r => r).SequenceEqual(facts.TemperatureMonthlyC.SelectMany(r => r))
			&& LandscapeMetrics.Density(read).SequenceEqual(LandscapeMetrics.Density(facts))
			&& read.Rivers.Downstream.SequenceEqual(facts.Rivers.Downstream)
			&& read.Lakes.OutletCell.SequenceEqual(facts.Lakes.OutletCell)
			&& read.SpatialIndex.NearestRiverCell.SequenceEqual(facts.SpatialIndex.NearestRiverCell)
			&& read.WaterSystem.Next.SequenceEqual(facts.WaterSystem.Next)
			&& read.Lakes.VolumeKm3.SequenceEqual(facts.Lakes.VolumeKm3)
			&& read.Rivers.MonthlyDischargeM3s.SelectMany(r => r)
				.SequenceEqual(facts.Rivers.MonthlyDischargeM3s.SelectMany(r => r)), "存档还原结果不一致");

	}

	static void Export(WorldFacts facts, float[] original, int seed, string directory, float[] density, StaticTerrainStyle style)
	{
		Directory.CreateDirectory(directory);
		string prefix = Path.Combine(directory, $"earthlike-{seed}");
		string title = style == StaticTerrainStyle.Regional ? $"区域地形 · {seed}" : $"静态世界 · {seed}";
		SaveAndVerify(facts, prefix + ".wmap", title);
		var ball = facts.Ball;
		using var writer = new StreamWriter(new FileStream(prefix + ".csv", FileMode.CreateNew, FileAccess.Write));
		writer.WriteLine("h3,latDeg,lngDeg,initialM,staticM,downstream,flowM3s,lake" + (density == null ? "" : ",peoplePerKm2"));
		for (int i = 0; i < original.Length; i++)
		{
			int lake = LakeAt(facts, i);
			var row = FormattableString.Invariant(
				$"{ball.CellIds[i]:x},{ball.Geo.LatDeg[i]},{ball.Geo.LngDeg[i]},{original[i]},{facts.HeightM[i]},{facts.Rivers.Downstream[i]},{facts.Rivers.DischargeM3s(i):F3},{lake}");
			writer.WriteLine(density == null ? row : row + FormattableString.Invariant($",{density[i]:F6}"));
		}
	}
}
