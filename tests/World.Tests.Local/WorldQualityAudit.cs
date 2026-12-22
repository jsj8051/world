using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using World.Application.Generation;
using World.Application.Loading;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils.H3;

namespace World.Tests;

/// <summary>从正式生成入口逐个生成样本。计时和托管分配量均排除检查与制图。</summary>
internal static class WorldQualityAudit
{
	static readonly (ContinentLayout Layout, int[] Seeds)[] Groups =
	[
		(ContinentLayout.Earthlike, [42, 59, 31007, 204701, 204702]),
		(ContinentLayout.Pangea, [7, 60, 31008, 204703, 204704]),
		(ContinentLayout.Archipelago, [123, 61, 31009, 204705, 204706]),
		(ContinentLayout.ManyContinents, [88, 62, 31010, 204707, 204708])
	];

	static readonly (ContinentLayout Layout, int[] Seeds)[] ValidationGroups =
	[
		(ContinentLayout.Earthlike, [501101, 501102, 501103, 501104, 501105]),
		(ContinentLayout.Pangea, [501201, 501202, 501203, 501204, 501205]),
		(ContinentLayout.Archipelago, [501301, 501302, 501303, 501304, 501305]),
		(ContinentLayout.ManyContinents, [501401, 501402, 501403, 501404, 501405])
	];

	internal static void Run(string directory, bool validation)
	{
		Directory.CreateDirectory(directory);
		using var output = new StreamWriter(new FileStream(Path.Combine(directory, "quality.csv"), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
		using var basins = new StreamWriter(File.Open(Path.Combine(directory, "closed-basins.csv"), FileMode.CreateNew));
		basins.WriteLine("layout,seed,terminal,areaKm2,highlandKm2,bottomM,spillM,depthM,meanRainGrade");
		output.WriteLine("layout,seed,seconds,allocatedMiB,majorLandmasses,largestLandPct,closedBasins,wetClosedPct,riverCells,lakes,rainGrade,desertPct,forestPct," + LandscapeMetrics.Columns + ",highlandSeaDrainPct,largeClosedPct," + TerrainFormMetrics.Columns + "," + ClimatePatternMetrics.Columns + "," + RiverFormMetrics.Columns + "," + MapPatternMetrics.Columns + "," + LandformMetrics.Columns + "," + InteriorMetrics.Columns + "," + ContinentalShapeMetrics.Columns);
		int[] pixels = null;
		foreach (var (layout, seeds) in validation ? ValidationGroups : Groups)
		foreach (int seed in seeds)
		{
			var spec = new WorldSpec { Layout = layout, Seed = seed };
			var job = new WorldGenerationJob();
			long allocated = GC.GetTotalAllocatedBytes(true);
			var watch = Stopwatch.StartNew();
			var facts = job.Run(spec, WorldGenerationPresets.Production, default).Source.Facts;
			watch.Stop();
			double mib = (GC.GetTotalAllocatedBytes(true) - allocated) / 1048576d;
			StaticWaterTests.CheckWater(facts);
			pixels ??= PixelCells(facts.Ball);
			Program.True(StaticWaterAudit.CountLowRims(facts) == 0, $"{layout} {seed} 湖面越过盆缘");
			string row = FormattableString.Invariant($"{layout},{seed},{watch.Elapsed.TotalSeconds:F3},{mib:F1},") + Measure(facts)
				+ MeasureDrainage(facts, layout, seed, basins)
				+ "," + TerrainFormMetrics.Measure(facts.Ball, facts.HeightM.ToArray(), facts.SeaLevelM)
				+ "," + ClimatePatternMetrics.Measure(facts)
				+ "," + RiverFormMetrics.Measure(facts)
				+ "," + MapPatternMetrics.Lowlands(facts)
				+ "," + MapPatternMetrics.RiverTurns(facts, Path.Combine(directory, $"{layout}-{seed}.curves"))
				+ "," + LandformMetrics.Measure(facts, Path.Combine(directory, $"{layout}-{seed}.forms"), pixels)
				+ "," + InteriorMetrics.Measure(facts, Path.Combine(directory, $"{layout}-{seed}.interior"), pixels)
				+ "," + ContinentalShapeMetrics.Measure(facts.Ball, facts.FinalLand.ToArray(), facts.FinalDistToCoast.ToArray(), facts.FinalDistToLand.ToArray());
			output.WriteLine(row);
			output.Flush();
			Console.WriteLine(row);
			using var data = File.Open(Path.Combine(directory, $"{layout}-{seed}.bin"), FileMode.CreateNew);
			data.Write(DrainageMap(facts, pixels));
			TerrainFormMetrics.WriteRelief(Path.Combine(directory, $"{layout}-{seed}.i16"), facts, pixels);
			ClimatePatternMetrics.WriteMap(Path.Combine(directory, $"{layout}-{seed}.climate"), facts, pixels);
			RiverFormMetrics.WriteChannels(Path.Combine(directory, $"{layout}-{seed}.rivers"), facts);
		}
	}

	// 按最终下游链归属统计汇水区。溢流面只用于估计到海洋的最低障碍，不改写实际水系。
	static string MeasureDrainage(WorldFacts facts, ContinentLayout layout, int seed, TextWriter output)
	{
		var graph = facts.Basins;
		var area = facts.Ball.ExactCellAreasKm2;
		var spill = BasinSpillSurface.Build(facts.Ball, facts.HeightM.ToArray(), facts.SeaLevelM);
		var total = new double[graph.BasinCount];
		var high = new double[graph.BasinCount];
		var rain = new double[graph.BasinCount];
		for (int i = 0; i < graph.BasinId.Length; i++)
		{
			int basin = graph.BasinId[i];
			if (basin < 0) continue;
			total[basin] += area[i];
			if (facts.HeightM[i] - facts.SeaLevelM >= 900) high[basin] += area[i];
			rain[basin] += area[i] * (int)facts.EnvironmentByCell[i].Rainfall;
		}
		double highToSea = 0, largeClosed = 0;
		for (int b = 0; b < graph.BasinCount; b++)
		{
			int cell = graph.Outlet[b];
			if (graph.TerminatesAtOcean[cell])
			{
				highToSea += high[b];
				continue;
			}
			if (total[b] >= 1_000_000) largeClosed += total[b];
			float bottom = facts.HeightM[cell] - facts.SeaLevelM;
			float sill = spill[cell] - facts.SeaLevelM;
			output.WriteLine(FormattableString.Invariant(
				$"{layout},{seed},{cell},{total[b]:F1},{high[b]:F1},{bottom:F2},{sill:F2},{sill - bottom:F2},{rain[b] / total[b]:F1}"));
		}
		double highArea = high.Sum();
		return FormattableString.Invariant($",{(highArea > 0 ? 100 * highToSea / highArea : 0):F2},{100 * largeClosed / total.Sum():F2}");
	}

	static string Measure(WorldFacts facts)
	{
		var area = facts.Ball.ExactCellAreasKm2;
		var land = facts.FinalLand;
		var continents = new double[facts.FinalLandmassCount];
		Program.True(continents.Length > 0 && land.Contains(false), "样本需要海洋与陆地");
		double wetClosed = 0, rain = 0, desert = 0, forest = 0;
		for (int i = 0; i < land.Length; i++)
		{
			Program.True(land[i] == (facts.HeightM[i] > facts.SeaLevelM), "海陆分类与海拔不一致");
			if (!land[i]) continue;
			continents[facts.FinalLandmassId[i]] += area[i];
			int grade = (int)facts.EnvironmentByCell[i].Rainfall;
			Program.True(grade is >= 0 and <= 6 && Enum.IsDefined(facts.EnvironmentByCell[i].Temperature), "气候数据无效");
			rain += area[i] * grade;
			if (grade >= 4 && !facts.Basins.TerminatesAtOcean[i]) wetClosed += area[i];
			if (facts.EnvironmentByCell[i].Koppen is BiomeType.HotDesert or BiomeType.ColdDesertKoppen) desert += area[i];
			if (facts.EnvironmentByCell[i].Koppen is BiomeType.TropicalRainforest or BiomeType.TropicalMonsoon) forest += area[i];
		}
		double total = continents.Sum();
		int major = continents.Count(a => a >= 1_000_000);
		return FormattableString.Invariant($"{major},{100 * continents.Max() / total:F2},{facts.Basins.EndorheicBasinCount},{100 * wetClosed / total:F2},{facts.RiverTopology.RiverCellCount},{facts.Lakes.LakeCount},{rain / total:F1},{100 * desert / total:F2},{100 * forest / total:F2},")
			+ LandscapeMetrics.Measure(facts, LandscapeMetrics.Density(facts));
	}

	// 等经纬抽样仅供查看。统计量直接在球面格上按真实面积计算。
	static int[] PixelCells(Ball ball)
	{
		const int width = 960, height = 480;
		var pixels = new int[width * height];
		for (int y = 0; y < height; y++)
		for (int x = 0; x < width; x++)
		{
			var point = new LatLng((0.5 - (y + 0.5) / height) * Math.PI, ((x + 0.5) / width - 0.5) * 2 * Math.PI);
			pixels[y * width + x] = ball.CellIndexOf(H3.LatLngToCell(point, ball.Res));
		}
		return pixels;
	}

	static byte[] DrainageMap(WorldFacts facts, int[] pixels)
	{
		var colors = new byte[facts.HeightM.Length];
		for (int i = 0; i < colors.Length; i++)
		{
			if (!facts.FinalLand[i]) continue;
			colors[i] = facts.Basins.TerminatesAtOcean[i] ? (byte)1 : (int)facts.EnvironmentByCell[i].Rainfall < 4 ? (byte)2 : (byte)3;
			if (facts.Rivers.DischargeM3s(i) >= 500) colors[i] = 4;
			if (facts.EnvironmentByCell[i].Koppen == null) colors[i] = 5;
		}
		return Array.ConvertAll(pixels, i => colors[i]);
	}
}
