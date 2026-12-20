using System.Collections.Generic;

namespace World.Tests;

/// <summary>较慢的生产/回归用例；默认快速运行不执行，用 --all 或 --suite production 显式运行。</summary>
internal sealed class ProductionSuite : ITestSuite
{
	public string Name => "production";
	public int Order => 90;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("World regression rejects invalid metrics and fingerprint drift", WorldGenerationRegression.RejectsInvalidMetricsAndFingerprintDrift),
		new TestCase("雕刻会话和跳转逐轮发布完整地图", SculptingGenerationTests.SculptingSessionPublishesEveryCompleteRound),
		new TestCase("配置页各类布局直接生成最终地理地图", MapGenerationTests.AllLayoutsUseStaticGeneration),
		new TestCase("取消地理生成不交付半成品", MapGenerationTests.CancellationDoesNotPublishMap),
		new TestCase("生产地图生成后可保存、浏览并启动文明", MapGenerationTests.ProductionMapRoundTrip),
	};
}
