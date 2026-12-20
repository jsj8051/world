using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using World.Application.World;
using World.Data;
using World.Logic;

namespace World.Tests;

internal static class SculptingBatchTests
{
	internal static void UnpublishedRoundsKeepTheCompleteFinalWorld()
	{
		var spec = new WorldSpec { Seed = 42 };
		var simulation = new WorldGenSimulation(1, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var complete = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var batch = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var modules = new List<string>();
		string expectedAtFive = null;
		for (int round = 1; round <= 6; round++)
		{
			var expected = complete.PrepareNext(default);
			complete.Commit(expected);
			if (round < 5) batch.AdvanceState(default, modules.Add);
			else
			{
				var actual = batch.PrepareNext(default);
				batch.Commit(actual);
				Program.True(PlateFractureAudit.Fingerprint(actual) == PlateFractureAudit.Fingerprint(expected),
					"延后展示后，最终轮及后续轮的地形、气候、洋流、逐月水库存与流量逐位一致");
				Program.True(Snapshot(actual.Presentation.Facts) == Snapshot(expected.Presentation.Facts)
					&& actual.Presentation.Facts.BiomeByCell.SequenceEqual(expected.Presentation.Facts.BiomeByCell),
					"完整地图包含相同的构造、湖泊、河线、查询索引与群系");
				Program.True(actual.Round.Candidate.ModuleStates.Find<PlateDamageState>().Values
					.SequenceEqual(expected.Round.Candidate.ModuleStates.Find<PlateDamageState>().Values),
					"中间轮保留逐轮累积的板块损伤");
				if (round == 5) expectedAtFive = Snapshot(expected.Presentation.Facts);
			}
		}
		Program.True(modules.Count(id => id == "climate") == 4 && modules.Count(id => id == "water.cycle") == 4
			&& modules.Count(id => id == "surface.erosion") == 4
			&& !modules.Any(id => id is "hydrology" or "biome.classification" or "index"),
			"未发布的每轮仍结算气候和水循环，展示模块在完整轮运行");
		Program.True(batch.CompletedRounds == 6 && simulation.Facts == null, "状态推进不提前发布地图");

		var jobSimulation = new WorldGenSimulation(1, 2);
		var job = SculptingInitialization.Prepare(jobSimulation, spec, default);
		Program.True(job.Sculpting.CompletedRounds == 0 && job.State.Facts.SculptingRoundIndex == 0
			&& jobSimulation.Facts == null, "初始化不推进演化，也不提前发布");
		for (int i = 0; i < 4; i++) job.Sculpting.AdvanceState(default);
		var fifth = job.Sculpting.PrepareNext(default);
		job.Sculpting.Commit(fifth);
		Program.True(job.Sculpting.CompletedRounds == 5 && Snapshot(fifth.Presentation.Facts) == expectedAtFive,
			"第 0 轮的派生展示数据不影响后续演化结果");
	}

	internal static void CanceledStateAdvanceDoesNotCommitOrStaleCandidates()
	{
		var spec = new WorldSpec { Seed = 42 };
		var simulation = new WorldGenSimulation(1, 2);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, default);
		var generation = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var prepared = generation.PrepareNext(default);
		using var cancellation = new CancellationTokenSource();
		bool canceled = false;
		try
		{
			generation.AdvanceState(cancellation.Token, id => { if (id == "water.cycle") cancellation.Cancel(); });
		}
		catch (OperationCanceledException) { canceled = true; }
		Program.True(canceled && generation.CompletedRounds == 0, "中间轮取消不提交受力、地形或水库存");
		generation.Commit(prepared);
		var stale = generation.PrepareNext(default);
		generation.AdvanceState(default);
		Program.Throws(() => generation.Commit(stale), "推进状态后拒绝基于旧轮次的完整候选");
		Program.True(generation.CompletedRounds == 2, "过期候选不修改已提交状态");
	}

	static string Snapshot(WorldFacts facts)
		=> JsonSerializer.Serialize(GeographySnapshotCapture.Capture(facts,
			Guid.Parse("22859e65-72a9-41dc-8fa6-0f9dcba18c61"), "batch", "", DateTimeOffset.UnixEpoch, "tests"),
			new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals });
}
