using System.Collections.Generic;

namespace World.Tests;

internal sealed class CoreSuite : ITestSuite
{
	public string Name => "core";
	public int Order => 10;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("导入地图的真实格面积遵循格号顺序", GridAreaTests.ImportedOrder),
		new TestCase("球面高斯平滑按局部邻域归一化", GridComputationTests.SphericalSmoothingUsesNormalizedLocalWeights),
		new TestCase("邻格下降严格且同高按格号选择", GridComputationTests.DownhillNeighborRequiresStrictDescent),
		new TestCase("分位样本按筛选顺序抽取并隔离各轮数据", GridComputationTests.QuantilesRespectSelectionAndStride),
		new TestCase("从分界两侧传播保持图距和等距源选择", GridComputationTests.PartitionHopsMatchIndependentSearches),
		new TestCase("多源图距与最近源标签同步传播", GridComputationTests.NearestSourcesPreserveLabelsAndTieOrder),
		new TestCase("分块计算恰好覆盖全部元素并响应取消", GridComputationTests.RangesCoverOnce),
		new TestCase("生产分辨率逆序导入保留球壳几何和邻接", GridComputationTests.ImportedGeometry),
		new TestCase("多遍平滑与逐格顺序运算一致", GridComputationTests.BlurMatchesSequentialPasses),
		new TestCase("倒序球壳的格心与最近格索引一致", NearestCellIndexTests.ImportedOrder),
		new TestCase("预取乱序完成时按提交顺序借还工作区", BatchPreparationTests.OrderedReuse),
		new TestCase("预取取消不再交付，准备失败能传回调用方", BatchPreparationTests.CancelAndFail),
	};
}
