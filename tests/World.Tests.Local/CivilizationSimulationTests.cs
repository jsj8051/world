using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Application.Civilization;
using World.Application.Layers;
using World.Application.Pages;
using World.Data;
using World.Data.Civilization;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>轻量文明演化的纯逻辑检查：承载场、确定性选址、人口增长、分裂与边界。</summary>
static class CivilizationSimulationTests
{
	public static void SessionRunsWithoutPresentation()
	{
		Ball ball = SmallBall();
		float[] capacity = UniformCapacity(ball, CellCapacity);
		var automatic = new CivilizationPlayback(new CivilizationSimulation(ball, capacity, SmallRules(), 7));
		var manual = new CivilizationSimulation(ball, capacity, SmallRules(), 7);
		automatic.Apply(new CivilizationCommand.SetSpeed(4));
		automatic.Apply(new CivilizationCommand.Play());
		automatic.Elapse(0.125);
		Program.True(!automatic.AdvanceIfDue(), "不足一回合时不能推进");
		automatic.Elapse(0.875);
		for (int turn = 0; turn < 4; turn++)
		{
			Program.True(automatic.AdvanceIfDue(), "经过的时间必须按倍率换算为回合");
			manual.AdvanceTurn();
		}
		Program.True(!automatic.AdvanceIfDue(), "已结算的时间不能重复使用");
		automatic.Apply(new CivilizationCommand.Pause());
		automatic.Elapse(2);
		Program.True(!automatic.AdvanceIfDue(), "暂停时不能累计回合");
		CheckSameVillages(automatic.CommitFrame().Snapshot, manual.Capture());
	}

	static void CheckSameVillages(CivilizationSnapshot actual, CivilizationSnapshot expected)
	{
		Program.True(actual.Turn == expected.Turn && actual.TotalPopulation == expected.TotalPopulation
			&& actual.Villages.Select(v => (v.CellId, v.Population))
				.SequenceEqual(expected.Villages.Select(v => (v.CellId, v.Population))),
			"同种子按时间、快进与手动单步应得到相同村庄");
	}

	static CivilizationFrame WaitFor(CivilizationConnection connection, Func<CivilizationFrame, bool> condition)
	{
		CivilizationFrame frame = null;
		bool done = SpinWait.SpinUntil(() =>
		{
			frame = connection.ReadLatest();
			return frame.Status == EvolutionControlStatus.Faulted || condition(frame);
		}, TimeSpan.FromSeconds(10));
		Program.True(done && frame.Status != EvolutionControlStatus.Faulted,
			$"后台会话未按预期完成，状态 {frame.Status}，回合 {frame.Snapshot?.Turn}，错误 {frame.Error}");
		return frame;
	}

	public static void QueuedCommandsAndIndependentClock()
	{
		var world = StaticWorldGenerator.Generate(new Ball(1, PlanetGeometry.ProductionRadius), new WorldSpec());
		using var first = new CivilizationSession(world, new CivilizationConfig());
		using var second = new CivilizationSession(world, new CivilizationConfig());
		var controller = new CivilizationEvolutionController(first.Connection.Post);
		controller.Step();
		controller.Step();
		controller.Seek(2);
		var rejected = WaitFor(first.Connection, frame => frame.Error != null);
		Program.True(rejected.Snapshot.Turn == 2 && rejected.Error.Contains("当前回合"), "同一批命令必须依次处理");
		controller.Seek(long.MaxValue);
		var tooFar = WaitFor(first.Connection, frame => frame.Error?.Contains("超过") == true);
		Program.True(ReferenceEquals(rejected.Snapshot, tooFar.Snapshot), "无效命令不能推进或替换快照");
		controller.Seek(60);
		var target = WaitFor(first.Connection, frame => frame.Snapshot?.Turn == 60);
		Program.True(target.Status == EvolutionControlStatus.Paused && target.Error == null, "目标轮和暂停状态要一起发布");
		for (int turn = 0; turn < 60; turn++) second.Connection.Post(new CivilizationCommand.Step());
		CheckSameVillages(target.Snapshot, WaitFor(second.Connection, frame => frame.Snapshot?.Turn == 60).Snapshot);
		controller.SetSpeed(4);
		controller.Play();
		WaitFor(first.Connection, frame => frame.Snapshot?.Turn > 60);
		controller.Pause();
		var paused = WaitFor(first.Connection, frame => frame.Status == EvolutionControlStatus.Paused);
		Program.True(paused.Snapshot.Turn > 60 && second.Connection.ReadLatest().Snapshot.Turn == 60,
			"没有页面或外部 Tick 时播放仍需独立运行，且不能推进另一会话");
	}

	public static void LongSeekCanBeInterrupted()
	{
		var world = StaticWorldGenerator.Generate(new Ball(1, PlanetGeometry.ProductionRadius), new WorldSpec());
		using var session = new CivilizationSession(world, new CivilizationConfig());
		var connection = session.Connection;
		var controller = new CivilizationEvolutionController(connection.Post);
		controller.Seek(int.MaxValue);
		var progress = WaitFor(connection, frame => frame.Status == EvolutionControlStatus.Seeking && frame.Snapshot.Turn > 0);
		controller.Pause();
		var stopped = WaitFor(connection, frame => frame.Status == EvolutionControlStatus.Paused);
		Program.True(stopped.Snapshot.Turn >= progress.Snapshot.Turn && stopped.Snapshot.Turn < int.MaxValue,
			"快进应能在完整回合之间暂停");
		controller.Step();
		WaitFor(connection, frame => frame.Snapshot.Turn == stopped.Snapshot.Turn + 1);
		controller.Seek(int.MaxValue);
		WaitFor(connection, frame => frame.Status == EvolutionControlStatus.Seeking);
		session.Dispose();
		var final = connection.ReadLatest();
		controller.Step();
		using var replacement = new CivilizationSession(world, new CivilizationConfig());
		replacement.Connection.Post(new CivilizationCommand.Step());
		WaitFor(replacement.Connection, frame => frame.Snapshot?.Turn == 1);
		Program.True(ReferenceEquals(final, connection.ReadLatest()), "结束会话后，旧命令和未完成的快进不能继续发布");
	}

	public static void DisplayUsesOneCompleteSnapshot()
	{
		var rows = new[] { new Village(1, 42, 12) };
		var independent = new CivilizationSnapshot(0, rows);
		rows[0] = new Village(1, 43, 99);
		Program.True(independent.TryGetPopulation(42, out int old) && old == 12
			&& !independent.TryGetPopulation(43, out _) && independent.Villages[0].CellId == 42,
			"调用方修改原数组不能改变已发布的村庄");
		Ball ball = SmallBall();
		var simulation = new CivilizationSimulation(ball, UniformCapacity(ball, CellCapacity), SmallRules(), 7);
		var layer = new VillageLayerSource();
		int redraws = 0;
		layer.Changed += () => redraws++;
		var first = simulation.Capture();
		var village = first.Villages[0];
		layer.Refresh(first);
		for (int turn = 0; turn < 5; turn++) simulation.AdvanceTurn();
		var next = simulation.Capture();
		Program.True(layer.TryGetPopulation(village.CellId, out int shown) && shown == village.Population
			&& shown != next.Villages[0].Population, "点选应锁定到已显示的快照");
		Program.True(layer.Refresh(next) && !layer.Refresh(next) && redraws == 1
			&& layer.TryGetPopulation(village.CellId, out int updated) && updated == next.Villages[0].Population,
			"只有人口变化时更新点选读数，圆点位置保持不变");
		for (int turn = 0; turn < 200; turn++) simulation.AdvanceTurn();
		layer.Refresh(simulation.Capture());
		Program.True(redraws == 2 && layer.Current.Count > first.OccupiedCells.Count,
			"出现新村庄需要刷新位置，旧快照保持不变");
	}

	public static void RestoreAfterUnpublishedTurns()
	{
		Ball ball = SmallBall();
		float[] capacity = UniformCapacity(ball, CellCapacity);
		var rules = SmallRules() with { InitialPopulation = 40.4f };
		var expected = new CivilizationSimulation(ball, capacity, rules, 7);
		var simulation = new CivilizationSimulation(ball, capacity, rules, 7);
		var playback = new CivilizationPlayback(simulation);
		playback.Apply(new CivilizationCommand.SetSpeed(4));
		playback.Apply(new CivilizationCommand.Play());
		playback.Apply(new CivilizationCommand.Seek(1000));
		for (int turn = 0; turn < 7; turn++)
		{
			playback.AdvanceIfDue();
			expected.AdvanceTurn();
		}
		var published = playback.CommitFrame();
		for (int turn = 0; turn < 250; turn++) playback.AdvanceIfDue();
		Program.True(simulation.SettlementCount > published.Snapshot.Villages.Count, "恢复前应产生未提交的新村庄");
		playback.RestoreLastFrame();
		Program.True(playback.Status == EvolutionControlStatus.Paused && !playback.AdvanceIfDue(),
			"恢复不能延续原来的快进任务");
		CheckSameVillages(playback.CommitFrame().Snapshot, expected.Capture());
		playback.Apply(new CivilizationCommand.Play());
		for (int turn = 0; turn < 250; turn++)
		{
			playback.Elapse(0.25);
			Program.True(playback.AdvanceIfDue() && !playback.AdvanceIfDue(), "恢复后应保留 4 倍速且不补算旧时间");
			expected.AdvanceTurn();
			CheckSameVillages(playback.CommitFrame().Snapshot, expected.Capture());
		}
	}

	public static void FailedSnapshotKeepsCommittedTurn()
	{
		Ball ball = SmallBall();
		var rules = SmallRules() with
		{
			InitialSettlements = 2, MaxSettlements = 2, InitialPopulation = 600_000_000f, GrowthRate = 2f
		};
		var playback = new CivilizationPlayback(new CivilizationSimulation(ball, UniformCapacity(ball, 1_500_000_000f), rules, 7));
		var initial = playback.CommitFrame();
		playback.Apply(new CivilizationCommand.Step());
		Program.Throws(() => playback.CommitFrame(), "总人口溢出时不能提交回合");
		playback.RestoreLastFrame();
		CheckSameVillages(playback.CommitFrame().Snapshot, initial.Snapshot);
	}

	public static void ExpansionSitesRespectOccupancy()
	{
		int[][] neighbors = [[1], [0, 3, 2], [1, 4], [1], [2]];
		var sites = new SettlementSites(ReadOnlyColumn.Own(Array.ConvertAll(neighbors, row => new ReadOnlyRow<int>(row))), [10, 0, 20, 20, 100], 2);
		sites.Occupy(0);
		Program.True(sites.TryFindExpansionSite(0, out int first) && first == 2, "半径内同分按格号，不能越过搜索半径");
		sites.Occupy(first);
		Program.True(sites.TryFindExpansionSite(0, out int second) && second == 3, "占用后应改选其余格子");
		sites.Occupy(second);
		Program.True(!sites.TryFindExpansionSite(0, out _) && !sites.TryFindExpansionSite(0, out _),
			"满占的邻域不能重复分裂");
		sites.Reset();
		sites.Occupy(0);
		Program.True(sites.TryFindExpansionSite(0, out int restored) && restored == first, "回退释放格子后必须恢复可选状态");
	}

	public static void SettlementsStabilizeOnlyAfterAllChanges()
	{
		Ball ball = SmallBall();
		var rules = SmallRules() with { InitialSettlements = 1, MaxSettlements = 1, InitialPopulation = 1f };
		var growing = new CivilizationSimulation(ball, UniformCapacity(ball, 10f), rules, 7);
		growing.AdvanceTurn();
		Program.True(growing.Capture().TotalPopulation == 1, "首轮微小增长尚未显示");
		for (int turn = 0; turn < 50; turn++) growing.AdvanceTurn();
		Program.True(growing.Capture().TotalPopulation > 1, "整数读数未变化不能冻结浮点人口");

		var splitting = new CivilizationSimulation(ball, UniformCapacity(ball, 1f), rules with { MaxSettlements = 4 }, 7);
		var initial = splitting.Capture();
		for (int turn = 0; turn < 10; turn++) splitting.AdvanceTurn();
		var stable = splitting.Capture();
		Program.True(stable.Villages.Count == 4 && initial.Villages.Count == 1, "人口不增长时仍可分裂出新村庄");
		splitting.AdvanceTurn();
		var next = splitting.Capture();
		Program.True(next.Turn == 11 && stable.Turn == 10 && ReferenceEquals(next.Villages, stable.Villages),
			"稳态继续推进年份，同时复用只读村庄表");
	}

	const float CellCapacity = 1000f;

	static Ball SmallBall() => new(0, 6371f);

	static float[] UniformCapacity(Ball ball, float capacity)
	{
		var field = new float[ball.CellIds.Length];
		Array.Fill(field, capacity);
		return field;
	}

	static CivilizationRules SmallRules() => new()
	{
		InitialSettlements = 5,
		InitialSpacingRad = 0.3,
		MaxSettlements = 12,
		SplitSearchHops = 2,
	};

	public static void CapacityRejectsWaterIceAndDesert()
	{
		Ball ball = SmallBall();
		int cellCount = ball.CellIds.Length;
		var cells = new CellEnvironment[cellCount];
		Array.Fill(cells, new CellEnvironment(Landform.Plain, ElevationLevel.Low, TemperatureLevel.Mild,
			RainfallLevel.Abundant, ThermalSeason.Seasonal, RainSeason.Even, BiomeType.HumidSubtropical));
		var distToCoast = new int[cellCount];
		var waterAccess = new WaterAccess[cellCount];
		Array.Fill(distToCoast, 5);

		cells[0] = default;
		cells[1] = cells[1] with { Koppen = BiomeType.IceCap };
		cells[2] = cells[2] with { Koppen = BiomeType.HotDesert };
		cells[3] = cells[3] with { Temperature = TemperatureLevel.Frigid };

		float[] water = SettlementCapacityField.Build(ball, cells, distToCoast, waterAccess, EnvironmentRules.Viewing);
		Program.True(water[0] == 0f, "海格承载必须为 0。");
		Program.True(water[1] == 0f, "冰原承载必须为 0。");
		Program.True(water[2] > 0f, "沙漠承载可为正但很低。");
		Program.True(water[2] < water[4], "沙漠承载必须低于湿润亚热带。");
		Program.True(water[3] < water[4], "严寒格承载必须低于温带格。");

		var nearWater = new int[cellCount];
		Array.Fill(waterAccess, WaterAccess.Seasonal);
		var seasonal = SettlementCapacityField.Build(ball, cells, distToCoast, waterAccess, EnvironmentRules.Viewing);
		Array.Fill(waterAccess, WaterAccess.Perennial);
		var perennial = SettlementCapacityField.Build(ball, cells, distToCoast, waterAccess, EnvironmentRules.Viewing);
		Program.True(water[2] < seasonal[2] && seasonal[2] < perennial[2], "旱地的季节性水源只提供有限加成");
		float[] watered = SettlementCapacityField.Build(ball, cells, nearWater, waterAccess, EnvironmentRules.Viewing);
		Program.True(watered[4] > water[4], "靠海/靠河的承载必须更高。");

		Program.Throws(() => SettlementCapacityField.Build(ball, cells,
			new int[cellCount - 1], waterAccess, EnvironmentRules.Viewing), "承载场长度不一致必须拒绝。");
	}

	public static void InitialSettlementsAreDeterministic()
	{
		Ball ball = SmallBall();
		float[] capacity = UniformCapacity(ball, CellCapacity);
		var first = new CivilizationSimulation(ball, capacity, SmallRules(), 7).Capture();
		var second = new CivilizationSimulation(ball, capacity, SmallRules(), 7).Capture();

		Program.True(first.Turn == second.Turn, "同种子初始回合必须一致。");
		Program.True(first.Villages.Count == second.Villages.Count, "同种子初始村庄数必须一致。");
		for (int index = 0; index < first.Villages.Count; index++)
		{
			Program.True(first.Villages[index].CellId == second.Villages[index].CellId,
				$"同种子第 {index} 个村庄格必须一致。");
			Program.True(first.Villages[index].Population == second.Villages[index].Population,
				$"同种子第 {index} 个村庄人口必须一致。");
		}
		Program.True(first.Villages.Count == 5, "初始村庄数应达到目标（承载充足时）。");
	}

	public static void InitialSettlementsRespectSpacingAndCapacity()
	{
		Ball ball = SmallBall();
		float[] capacity = UniformCapacity(ball, CellCapacity);
		capacity[0] = 0f;
		var rules = SmallRules() with { InitialSettlements = 8, InitialSpacingRad = 0.5 };
		CivilizationSnapshot snapshot = new CivilizationSimulation(ball, capacity, rules, 3).Capture();

		Program.True(snapshot.Villages.Count <= 8, "初始村庄数不能超过目标。");
		float minimumCosine = MathF.Cos(0.5f);
		for (int left = 0; left < snapshot.Villages.Count; left++)
		{
			int leftCell = ball.CellIndexOf(snapshot.Villages[left].CellId);
			Program.True(leftCell != 0, "承载为 0 的格不能成为村庄。");
			for (int right = left + 1; right < snapshot.Villages.Count; right++)
			{
				int rightCell = ball.CellIndexOf(snapshot.Villages[right].CellId);
				Program.True(ball.CellDirs[leftCell].Dot(ball.CellDirs[rightCell]) <= minimumCosine,
					"初始村庄之间必须满足最小间距。");
			}
		}
	}

	public static void GrowthAndSplitStayBounded()
	{
		Ball ball = SmallBall();
		float[] capacity = UniformCapacity(ball, CellCapacity);
		var rules = new CivilizationRules
		{
			InitialSettlements = 1,
			InitialSpacingRad = 0.6,
			InitialPopulation = 10f,
			GrowthRate = 0.5f,
			SplitPopulationFraction = 0.5f,
			SplitPopulationShare = 0.25f,
			MaxSettlements = 40,
			SplitSearchHops = 2,
		};
		var simulation = new CivilizationSimulation(ball, capacity, rules, 11);
		for (int turn = 0; turn < 40; turn++) simulation.AdvanceTurn();
		CivilizationSnapshot snapshot = simulation.Capture();

		Program.True(snapshot.Turn == 40, "回合号必须随推进累加。");
		Program.True(snapshot.Villages.Count > 1, "人口超载必须分裂出新村庄。");
		Program.True(snapshot.Villages.Count <= rules.MaxSettlements, "村庄数不能超过上限。");
		Program.True(snapshot.TotalPopulation > 10, "总人口必须增长。");

		var cells = new HashSet<ulong>();
		foreach (Village village in snapshot.Villages)
		{
			Program.True(cells.Add(village.CellId), "一个格只能有一个村庄。");
			int cell = ball.CellIndexOf(village.CellId);
			Program.True(village.Population <= capacity[cell] + 1f, "村庄人口不能超过承载。");
		}

		ulong firstCell = snapshot.Villages[0].CellId;
		Program.True(snapshot.TryGetPopulation(firstCell, out int population), "已占据格必须能查到人口。");
		Program.True(population == snapshot.Villages[0].Population, "查到的村庄人口必须与快照一致。");
		Program.True(!snapshot.TryGetPopulation(0, out _), "无效格必须查不到人口。");
	}

	public static void RulesRejectInvalidValues()
	{
		Program.Throws(() => new CivilizationRules { InitialSettlements = 0 }.Validate(), "初始村庄数必须为正。");
		Program.Throws(() => new CivilizationRules { InitialSpacingRad = 0 }.Validate(), "初始间距必须为正。");
		Program.Throws(() => new CivilizationRules { GrowthRate = 0 }.Validate(), "增长率必须为正。");
		Program.Throws(() => new CivilizationRules { SplitPopulationFraction = 1 }.Validate(), "分裂门槛必须小于 1。");
		Program.Throws(() => new CivilizationRules { InitialSettlements = 10, MaxSettlements = 5 }.Validate(),
			"上限不能小于初始村庄数。");
	}

	public static void SnapshotRejectsInvalidRows()
	{
		Program.Throws(() => new CivilizationSnapshot(-1, Array.Empty<Village>()), "回合号不能为负。");
		Program.Throws(() => new CivilizationSnapshot(0, null), "村庄表不能为空引用。");
		Program.Throws(() => new CivilizationSnapshot(0, new Village[] { null }), "村庄表不能含空项。");
		Program.Throws(() => new Village(0, 42), "村庄 Id 必须为正。");
		Program.Throws(() => new Village(1, 0), "村庄格必须非零。");
		Program.Throws(() => new Village(1, 42, -1), "村庄人口不能为负。");

		var snapshot = new CivilizationSnapshot(3, new[]
		{
			new Village(1, 42, 120),
			new Village(2, 43, 30),
		});
		Program.True(snapshot.Turn == 3 && snapshot.Villages.Count == 2 && snapshot.TotalPopulation == 150,
			"快照必须汇总人口与村庄表。");
	}
}
