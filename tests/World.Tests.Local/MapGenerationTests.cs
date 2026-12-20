using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using World.Application.Civilization;
using World.Application.Generation;
using World.Application.Loading;
using World.Application.Storage;
using World.Data;
using World.Data.Civilization;
using World.Data.Generation;
using World.Data.Maps;
using World.Data.Work;
using World.Infrastructure;
using World.Infrastructure.Maps;
using World.Logic;
using World.Render;

namespace World.Tests;

internal static class MapGenerationTests
{
	internal static void CancellationDoesNotPublishMap()
	{
		using var cancellation = new CancellationTokenSource();
		var job = new WorldGenerationJob();
		var work = new List<WorkSignal>();
		job.Signal += signal =>
		{
			work.Add(signal);
			if (signal.StageId == "terrain") cancellation.Cancel();
		};
		try
		{
			job.Run(new WorldSpec(), new WorldGenerationOptions(1), cancellation.Token);
			throw new Exception("取消后仍交付了地图");
		}
		catch (OperationCanceledException error) when (error.CancellationToken == cancellation.Token)
		{
			Program.True(work[^1].StageId == "terrain"
				&& work.All(s => s.Kind is not (WorkSignalKind.JobCompleted or WorkSignalKind.JobFailed)),
				"中途取消应停止后续阶段，不报告成功或生成失败");
		}
	}

	internal static void AllLayoutsUseStaticGeneration()
	{
		var coastlines = new Dictionary<ContinentLayout, bool[]>();
		foreach (var layout in Enum.GetValues<ContinentLayout>())
		{
			var config = new GenerationConfig
			{
				Layout = layout, Seed = 777, SeaLevel = SeaLevelPreset.High, Relief = TerrainReliefPreset.Rugged,
				PlateCount = 10, Temperature = TemperaturePreset.Hot, Rainfall = RainfallPreset.Wet,
			};
			var spec = WorldGenerationSpecs.Create(config);
			using var flow = new WorldGenerationFlow(spec, new WorldGenerationOptions(2));
			var result = Generate(flow);
			var facts = result.Source.Facts;
			Program.True(result.Seed == 777 && facts.SeaLevelM == 100 && facts.Plates.Length == 10,
				$"{layout} 应采用已应用的种子、海平面和板块数");
			var expected = StaticWorldGenerator.Generate(facts.Ball, spec, style: StaticTerrainStyle.Regional,
				climateStyle: StaticClimateStyle.TerrainDriven).Facts;
			Program.True(facts.HeightM.SequenceEqual(expected.HeightM)
				&& facts.PrecipitationMm.SequenceEqual(expected.PrecipitationMm)
				&& facts.TemperatureC.SequenceEqual(expected.TemperatureC), $"{layout} 的地形和气候应可复现");
			var resolved = ContinentLayouts.Resolve(spec);
			if (coastlines.TryGetValue(resolved, out var coast))
				Program.True(coast.SequenceEqual(facts.FinalLand), "自动布局应与同种子解析出的指定布局相同");
			else
				coastlines.Add(resolved, facts.FinalLand);
		}
		foreach (var pair in coastlines)
			Program.True(coastlines.All(other => pair.Key == other.Key || !pair.Value.SequenceEqual(other.Value)),
				$"{pair.Key} 不能被替换为其他布局");
	}

	internal static void ProductionMapRoundTrip()
	{
		using var flow = WorldGenerationFlow.CreateProduction(new GenerationConfig());
		var timer = Stopwatch.StartNew();
		var result = Generate(flow);
		var facts = result.Source.Facts;
		Console.WriteLine($"  res{facts.Ball.Res} 生成 {facts.HeightM.Length:N0} 格，共 {timer.Elapsed.TotalSeconds:F2}s，" +
			$"河道 {facts.RiverTopology.RiverCellCount:N0} 格，湖泊 {facts.Lakes.LakeCount:N0} 个");
		Program.True(facts.Ball.Res == WorldGenerationPresets.ProductionRes
			&& facts.RiverTopology.RiverCellCount > 0 && facts.BiomeByCell.Any(b => b.HasValue),
			"正式地图应直接具备生产分辨率、河流和生物群系");
		StaticWaterTests.CheckWater(facts);
		var pixels = MapExporter.RenderPixels(result.Source, new TerrainMode(result.Source), 128, 64);
		Program.True(pixels.Length > 0 && pixels.Distinct().Count() > 4, "可从同一张地图导出地形图像");

		var directory = Directory.CreateTempSubdirectory("world-map-generation-");
		try
		{
			var path = GeneratedMapStorage.Save(result, directory.FullName);
			var entry = new GameMapCatalog(directory.FullName, GamePaths.MapDirectory).List().Single();
			Program.True(entry.FilePath == path && entry.Probe.Status == MapProbeStatus.HeaderReadable,
				"保存结果应在地图库中可见");
			var loader = new FileLoadComponent<GeographySnapshot>(new MapPackageFileStorage(), directory.FullName);
			var source = new MapBrowseJob(loader).Run(entry.FilePath, default);
			var restored = source.Facts;
			Program.True(restored.HeightM.SequenceEqual(facts.HeightM)
				&& restored.PrecipitationMm.SequenceEqual(facts.PrecipitationMm)
				&& restored.BiomeByCell.SequenceEqual(facts.BiomeByCell)
				&& restored.Rivers.IsRiver.SequenceEqual(facts.Rivers.IsRiver), "地图库重载后地图事实应一致");
			using var civilization = new CivilizationSession(source, new CivilizationConfig());
			var connection = civilization.Connection;
			connection.Post(new CivilizationCommand.Step());
			bool published = SpinWait.SpinUntil(() => connection.ReadLatest() is
				{ Snapshot.Turn: 1 } or { Status: EvolutionControlStatus.Faulted }, TimeSpan.FromSeconds(30));
			var frame = connection.ReadLatest();
			Program.True(published && frame.Snapshot?.Turn == 1 && ReferenceEquals(source.Facts, restored),
				$"保存的静态地图可直接用于文明演化。{frame.Error}");
		}
		finally { directory.Delete(recursive: true); }
	}

	static WorldGenerationResult Generate(WorldGenerationFlow flow)
	{
		flow.Start();
		var timer = Stopwatch.StartNew();
		var outcome = flow.Poll();
		while (outcome.State == WorldGenerationState.Running && timer.Elapsed < TimeSpan.FromMinutes(3))
		{
			Thread.Sleep(1);
			outcome = flow.Poll();
		}
		Program.True(outcome.State == WorldGenerationState.Succeeded, $"生成失败 {outcome.Failure?.Message}");
		var work = new List<WorkSignal>();
		while (flow.TryReadProgress(out var signal)) work.Add(signal);
		var stages = work.Where(s => s.Kind == WorkSignalKind.StageStarted).Select(s => s.StageId);
		Program.True(stages.SequenceEqual(new[] { "grid", "plate", "terrain", "climate", "hydrology", "index" })
			&& work[^1].Kind == WorkSignalKind.JobCompleted, "生成进度应按实际工序发布");
		var result = outcome.Result;
		Program.True(ReferenceEquals(flow.Poll().Result, result) && result.Source is not WorldGenSimulation
			&& result.Source.Facts is { SculptingRoundIndex: null, SourceTimeMa: null, Evolution: null,
				Rivers.MonthlyDischargeM3s.Length: 12 }, "一次性交付完整地图，无演化会话和轮次");
		return result;
	}
}
