using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using World.Data;
using World.Data.Maps;
using World.H3Grid;
using World.Logic;
using World.Render;
using World.Utils;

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
			var original = terrain.Geometry.HeightM.ToArray();
			if (style == StaticTerrainStyle.Regional)
			{
				var initial = BaseSurface.Build(ball, spec.Seed, spec.Terrain, spec.OceanFloor,
					plate.Facts.Crust, plate.Layout).HeightM;
				LandscapeMetrics.CheckShelf(facts, initial);
			}
			bool regional = style == StaticTerrainStyle.Regional;
			var drained = BasinDrainage.Shape(ball, original, facts.SeaLevelM, regional);
			var beforeDeltas = regional ? CheckDeltaCoasts(facts, drained) : facts.HeightM.ToArray();
			StaticWaterTests.CheckValleys(ball, drained, beforeDeltas, facts.SeaLevelM, regional);
			for (int i = 0; i < original.Length; i++)
			{
				bool fixedHeight = original[i] <= facts.SeaLevelM || ball.CellNeighbors[i].Any(j => original[j] <= facts.SeaLevelM);
				Program.True(fixedHeight ? original[i] == beforeDeltas[i] : beforeDeltas[i] > facts.SeaLevelM,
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

	// 分开验证新出露的浅滩与原有陆地的河谷。按原岸线检查，避免岸线外移后漏掉旧岸格。
	static float[] CheckDeltaCoasts(WorldFacts facts, float[] drained)
	{
		var ball = facts.Ball;
		float sea = facts.SeaLevelM;
		var before = facts.HeightM.ToArray();
		for (int i = 0; i < drained.Length; i++)
		{
			if (drained[i] > sea || !facts.FinalLand[i]) continue;
			Program.True(drained[i] >= sea - 120 && before[i] <= sea + 11 && facts.Basins.TerminatesAtOcean[i],
				"新陆面必须是可入海的低平浅滩");
			Program.True(ball.CellNeighbors[i].Any(j => facts.HeightM[j] > facts.HeightM[i]),
				"出露浅滩必须向内连接更高的陆地");
			before[i] = drained[i];
		}
		foreach (bool land in new[] { true, false })
		{
			var (_, oldCount) = GridConnectivity.Components(ball, i => (drained[i] > sea) == land);
			var (_, newCount) = GridConnectivity.Components(ball, i => facts.FinalLand[i] == land);
			Program.True(oldCount == newCount, "三角洲不得合并陆块、封闭水道或隔离海域");
		}
		return before;
	}

	static string Report(WorldFacts facts, float[] original, int seed, double seconds)
	{
		var before = new HydrologyFlowTopology(facts.Ball, original, facts.SeaLevelM);
		var after = facts.Rivers;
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
			"Earthlike · H3 res4 · 分级地貌与柯本气候", DateTimeOffset.UtcNow, "StaticWorldGenerator");
		MapPackageWriter.Write(snapshot, path);
		var read = ImportedWorldFactsFactory.Build(MapPackageReader.Read(path)).Facts;
		Program.True(read.HeightM.SequenceEqual(facts.HeightM)
			&& read.EnvironmentByCell.SequenceEqual(facts.EnvironmentByCell)
			&& LandscapeMetrics.Density(read).SequenceEqual(LandscapeMetrics.Density(facts))
			&& read.Rivers.Downstream.SequenceEqual(facts.Rivers.Downstream)
			&& read.Lakes.OutletCell.SequenceEqual(facts.Lakes.OutletCell)
			&& read.SpatialIndex.NearestRiverCell.SequenceEqual(facts.SpatialIndex.NearestRiverCell)
			&& read.WaterSystem.Next.SequenceEqual(facts.WaterSystem.Next)
			&& read.Lakes.VolumeKm3.SequenceEqual(facts.Lakes.VolumeKm3)
			&& read.Rivers.RunoffAccumKm3.SequenceEqual(facts.Rivers.RunoffAccumKm3)
			&& read.Rivers.SeasonalRunoffKm3.SequenceEqual(facts.Rivers.SeasonalRunoffKm3), "存档还原结果不一致");

	}

	static void Export(WorldFacts facts, float[] original, int seed, string directory, float[] density, StaticTerrainStyle style)
	{
		Directory.CreateDirectory(directory);
		string prefix = Path.Combine(directory, $"earthlike-{seed}");
		string title = style == StaticTerrainStyle.Regional ? $"区域地形 · {seed}" : $"静态世界 · {seed}";
		SaveAndVerify(facts, prefix + ".wmap", title);
		var ball = facts.Ball;
		var grades = RiverDisplayHierarchy.Build(facts);
		using var writer = new StreamWriter(new FileStream(prefix + ".csv", FileMode.CreateNew, FileAccess.Write));
		writer.WriteLine("h3,latDeg,lngDeg,initialM,staticM,downstream,flowM3s,lake" + (density == null ? "" : ",peoplePerKm2") + ",riverGrade,seasonalRiver");
		for (int i = 0; i < original.Length; i++)
		{
			int lake = LakeAt(facts, i);
			var row = FormattableString.Invariant(
				$"{ball.CellIds[i]:x},{ball.Geo.LatDeg[i]},{ball.Geo.LngDeg[i]},{original[i]},{facts.HeightM[i]},{facts.Rivers.Downstream[i]},{facts.Rivers.DischargeM3s(i):F3},{lake}");
			if (density != null) row += FormattableString.Invariant($",{density[i]:F6}");
			writer.WriteLine($"{row},{grades[i]},{(facts.Rivers.IsSeasonal(i) ? 1 : 0)}");
		}
	}
}
