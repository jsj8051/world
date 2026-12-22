using System.Collections.Generic;

namespace World.Tests;

internal sealed class ClimateSuite : ITestSuite
{
	public string Name => "climate";
	public int Order => 30;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("跳过分类、风和洋流可独立汇流与判源", ClimateBoundaryTests.HydrologyWithoutClassificationOrCirculation),
		new TestCase("替换降水改变径流并保持地形与路由", ClimateBoundaryTests.RainfallChangesOnlyRunoffOnFixedSurface),
		new TestCase("柯本分区排除海面和湖面，保留等高湖岸", ClimateBoundaryTests.ClassificationUsesFinalWaterSurface),
		new TestCase("只改保存分类不改变河格、流量与取水", ClimateBoundaryTests.SavedClassificationDoesNotDriveWater),
		new TestCase("逐月流量不依赖气候展示等级", ClimateBoundaryTests.MonthlyFlowIsIndependentOfDisplayGrades),
		new TestCase("等级与雨季覆盖十八类柯本气候", EnvironmentTests.KoppenGradesDistinguishRainSeasons),
		new TestCase("月份和半球决定季节变化且不越界", EnvironmentTests.MonthlyGradesRespectHemisphereAndBounds),
		new TestCase("气候预设影响分区并保持岸线", EnvironmentTests.ClimateControlsChangeRegionsWithoutMovingCoasts),
		new TestCase("背景风保留南北分量，弱风区雨影逐渐减弱", BackgroundWindTests.WeakWindReducesExposure),
		new TestCase("无季风山脊两侧的雨影跟随低空风和自转方向", BackgroundWindTests.RidgeRainFollowsLowWind),
		new TestCase("三层风场分别保持逐月矢量均值与标量均速", EnvironmentTests.AnnualWindMatchesMonthlyVectorsAndSpeeds),
		new TestCase("风与洋流从地图分区重建", EnvironmentTests.CirculationFollowsSavedGeography),
	};
}
