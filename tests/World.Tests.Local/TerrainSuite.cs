using System.Collections.Generic;

namespace World.Tests;

internal sealed class TerrainSuite : ITestSuite
{
	public string Name => "terrain";
	public int Order => 40;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("陆陆汇聚两侧成源", TectonicTests.ContinentalCollisionHasBothSides),
		new TestCase("陆洋汇聚陆侧恒上盘", TectonicTests.MixedCrustPutsArcOnContinentalSide),
		new TestCase("重洋壳俯冲", TectonicTests.DenseOceanPlateSubducts),
		new TestCase("等密度按板块号定上盘", TectonicTests.EqualDensityTieBreakFavorsLowerPlateId),
		new TestCase("同一板块对逐边壳型", TectonicTests.SamePlatePairUsesPerEdgeCrust),
		new TestCase("壳型省格数校验", TectonicTests.CrustFieldRejectsWrongProvinceCount),
		new TestCase("陆壳张裂两侧成裂谷", TectonicTests.ContinentalRiftUsesLocalCrust),
		new TestCase("陆洋张裂只在洋侧成脊", TectonicTests.MixedDivergenceOnlyRidgesOceanSide),
		new TestCase("走滑不产构造来源", TectonicTests.TransformYieldsNoSources),
		new TestCase("非法逐边运动被拒", TectonicTests.BadMotionIsRejected),
		new TestCase("最近来源胜出", TectonicTests.NearestSeedWins),
		new TestCase("通行谓词阻断传播", TectonicTests.PassableBlocksPropagation),
		new TestCase("截断半径停止传播", TectonicTests.CapStopsPropagation),
		new TestCase("同格多源取更短起始距离", TectonicTests.SameCellSeedKeepsSmallerDistanceAndId),
		new TestCase("自由板偏置向内陆递增", TerrainTests.FreeboardRisesInland),
		new TestCase("自由板偏置可关断", TerrainTests.FreeboardGoesSilent),
		new TestCase("自由板偏置校验掩码长度", TerrainTests.FreeboardRejectsWrongMaskLength),
		new TestCase("大陆边缘陆海共用接缝与宽度", TerrainTests.ContinentalMarginMeetsAtTheCrustBoundary),
		new TestCase("造山前的海陆基底与板块速度和构造地形参数无关", TerrainTests.InitialTerrainDoesNotAnticipateMotion),
		new TestCase("封闭浅海填到最低出口", TerrainTests.InlandShallowsFillToTheirLowestRim),
		new TestCase("静态造山可复现且保持海底与海岸", StaticTerrainTests.ReproducesLandAndSea),
		new TestCase("静态地形无汇聚时正确处理海平面与垂直倍率", StaticTerrainTests.RespectsHeightUnits),
		new TestCase("静态地形拒绝非法布局并响应取消", StaticTerrainTests.RejectsUnsupportedInputs),
		new TestCase("静态地形疏通新增孤坑并保留原始盆地", StaticTerrainTests.PreservesExistingBasin),
		new TestCase("静态河谷保留盆地边缘、海岸和下坡出口", StaticWaterTests.ValleyHasDownhillOutlet),
		new TestCase("浅鞍部连通相邻洼地，深盆底保持内流", StaticWaterTests.ShallowSaddleConnectsBasins),
		new TestCase("静态世界水系可复现且无环路", StaticWaterTests.RepresentativeYearIsReproducible),
		new TestCase("区域地形只在陆架附近形成海湾和岬角", RegionalTerrainTests.ShelfMovesWithinMargin),
		new TestCase("区域地形保留海峡和独立海域", RegionalTerrainTests.RestoresOnlyExistingStraits),
		new TestCase("区域山带支撑山口并保留峰谷", RegionalTerrainTests.SupportsSaddlesAndPreservesPeaks),
		new TestCase("区域地形的河湖可复现且无环路", StaticWaterTests.RegionalWorldIsReproducible),
	};
}
