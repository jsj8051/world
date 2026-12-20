using System.Collections.Generic;

namespace World.Tests
{
	internal sealed class CivilizationSuite : ITestSuite
	{
		public string Name => "civilization";
		public int Order => 75;

		public IReadOnlyList<TestCase> Cases() => new[]
		{
			new TestCase("无显示会话按时间与手动推进一致", CivilizationSimulationTests.SessionRunsWithoutPresentation),
			new TestCase("命令依序执行，独立时钟无需外部推进", CivilizationSimulationTests.QueuedCommandsAndIndependentClock),
			new TestCase("长距离快进可以暂停或结束会话", CivilizationSimulationTests.LongSeekCanBeInterrupted),
			new TestCase("人口与村庄位置来自同一份只读快照", CivilizationSimulationTests.DisplayUsesOneCompleteSnapshot),
			new TestCase("恢复保留小数人口、选址和倍率，取消未提交快进", CivilizationSimulationTests.RestoreAfterUnpublishedTurns),
			new TestCase("快照生成失败不覆盖恢复点", CivilizationSimulationTests.FailedSnapshotKeepsCommittedTurn),
			new TestCase("选址跨越不可居格并在回退后重新搜索", CivilizationSimulationTests.ExpansionSitesRespectOccupancy),
			new TestCase("稳态按精确人口与占地判定，保持逐年推进", CivilizationSimulationTests.SettlementsStabilizeOnlyAfterAllChanges),
			new TestCase("聚落承载场拒绝海格/冰原并受水源加成", CivilizationSimulationTests.CapacityRejectsWaterIceAndDesert),
			new TestCase("同种子初始村庄逐项一致", CivilizationSimulationTests.InitialSettlementsAreDeterministic),
			new TestCase("初始村庄满足最小间距且不占零承载格", CivilizationSimulationTests.InitialSettlementsRespectSpacingAndCapacity),
			new TestCase("人口增长与分裂保持承载边界", CivilizationSimulationTests.GrowthAndSplitStayBounded),
			new TestCase("演化参数拒绝非法值", CivilizationSimulationTests.RulesRejectInvalidValues),
			new TestCase("回合快照拒绝非法行", CivilizationSimulationTests.SnapshotRejectsInvalidRows),
		};
	}
}
