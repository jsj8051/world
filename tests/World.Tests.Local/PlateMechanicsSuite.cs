using System.Collections.Generic;

namespace World.Tests;

internal sealed class PlateMechanicsSuite : ITestSuite
{
	public string Name => "plate-mechanics";
	public int Order => 21;
	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("自动旋转按构造步长和种子角速度换算", PlateDrivingTests.GeneratedRotationUsesTectonicStep),
		new TestCase("亚格运动按相对速度识别活动边界", PlateDrivingTests.SubCellMotionPreservesActiveBoundaries),
		new TestCase("板块领地累计小转角并抵消反向运动", PlateDrivingTests.DiscreteTerritoriesAccumulateSmallTurns),
		new TestCase("领地交接不把邻板山脊复制到原地的陆壳", PlateDrivingTests.TerritoryChangeKeepsMaterialElevation),
		new TestCase("俯冲只按实际汇聚重叠搬运上盘基岩", PlateDrivingTests.SubductionTransfersOnlyConvergingBedrock),
		new TestCase("俯冲累积上盘山根，停驱后仍可侵蚀", PlateDrivingTests.SubductionBuildsErodibleRoots),
		new TestCase("陆缘岩浆增生受地幔库存和汇聚限制", PlateDrivingTests.ArcGrowthUsesFiniteMantle),
		new TestCase("亚格俯冲按当前速度支撑陆缘弧与海沟", PlateDrivingTests.SubductionReliefUsesCurrentSpeed),
		new TestCase("背景流持续驱动且共同运动无相对牵引", PlateDrivingTests.BackgroundRestoresRelativeMotion),
		new TestCase("洋壳俯冲牵引随冷却增强", PlateDrivingTests.OlderSlabDrivesConvergence),
		new TestCase("洋壳冷却随地表搬运并按参考年龄结算", PlateDrivingTests.OceanAgeFollowsTheSource),
		new TestCase("洋洋碰撞保留年轻上盘且活动剖面不重复写回", PlateDrivingTests.OceanCollisionRetainsYoungerPlate),
		new TestCase("山地负载挠曲按板块分担且可逆", PlateDrivingTests.FlexureRedistributesLoadOnOnePlate),
		new TestCase("方向接触平衡保留自由切向滑动", PlateMotionResponseTests.DirectionalEquilibriumPreservesFreeSliding),
		new TestCase("板界减薄的重力响应向内且整板力矩平衡", PlateMotionResponseTests.BoundaryPressureRestoresThinnedCrust),
		new TestCase("同一岸格在多条裂谷间分摊剩余伸展", PlateMotionResponseTests.SharedShoreRespectsBreakupBudget),
		new TestCase("已断裂陆壳不再摊满新增缺口", PlateMotionResponseTests.BreakupLeavesUnfilledSpace),
		new TestCase("亚格张开与汇聚共同守恒全陆壳薄片", PlateMotionResponseTests.SubCellExtensionBalancesContraction),
		new TestCase("陆内张开只分摊本轮减薄并保持同侧体积", PlateMotionResponseTests.RiftStrainStaysOnItsOwnSide),
		new TestCase("减薄沉降按当前厚度投影且不重复扣减", PlateMotionResponseTests.IsostasyUsesCurrentThicknessOnce),
		new TestCase("共同旋转及洋壳接触不受大陆阻力影响", PlateMotionResponseTests.CommonRotationAndOceanicContactsRemainUnconstrained),
		new TestCase("完整大陆张开传力、裂后释放且仍可受压", PlateMotionResponseTests.ContinentalTensionRequiresConnectedCrust),
		new TestCase("裂谷弱化区分剥蚀、伸展和损伤", PlateMotionResponseTests.RiftWeakeningDistinguishesErosionFromExtension),
		new TestCase("搬运前求解大陆接触和分布式运动", PlateMotionResponseTests.ContinentalContactChangesMotionBeforeTransport),
		new TestCase("区分板内差速减薄与整板刚体搬运", PlateMotionResponseTests.InteriorThinningRequiresDifferentialMotion),
		new TestCase("细化网格时山根总量与厚度保持接近", PlateMotionResponseTests.ShorteningConvergesWithGridRefinement),
		new TestCase("只分摊本轮缩短产生的新增山根", PlateMotionResponseTests.ShorteningSharesOnlyNewRoots),
		new TestCase("细化网格后陆陆汇聚仍可缩短", PlateMotionResponseTests.ClosingSurvivesGridRefinement),
		new TestCase("板内细格分担速度差并保留板界及平均运动", PlateMotionResponseTests.InteriorMotionPreservesContactsAndMean),
		new TestCase("板界交接和材料改变时复用求解器与重新建模一致", PlateMotionResponseTests.ReconstructionTracksOwnership),
		new TestCase("粗节点内部的厚壳参与重力载荷", PlateMotionResponseTests.InteriorCrustContributesToPressure),
		new TestCase("碰撞后的平均转角传递到下一轮", PlateMotionResponseTests.NextRoundInheritsResolvedTurns),
		new TestCase("自动驱动不逐轮重复扣除接触阻力", PlateMotionResponseTests.SustainedDrivingSurvivesContact),
		new TestCase("持续汇聚使平坦大陆增厚隆起", PlateMotionResponseTests.SustainedConvergenceBuildsRoots),
		new TestCase("全陆壳双板刚体重叠转为等体积山根", PlateMotionResponseTests.CollisionBudgetSeparatesInteriorShortening),
		new TestCase("均匀增厚仅投影一次且可越过高山线", PlateMotionResponseTests.UniformRootSupportsHighMountains),
		new TestCase("材料强度改变汇聚和内部形变分配", PlateMotionResponseTests.MaterialStrengthChangesDistributedDeformation),
		new TestCase("下地壳展宽随山根增厚逐渐加快", PlateMotionResponseTests.LowerCrustMobilityRisesAsRootsThicken),
		new TestCase("山根弱化只作用于增厚区且有上限", PlateMotionResponseTests.RootWeakeningIsConfinedToThickCrust),
		new TestCase("停止驱动后厚壳仍向外展宽", PlateMotionResponseTests.ThickenedCrustSpreadsAfterDrivingStops),
		new TestCase("叠加共同旋转不改变局部接触响应", PlateMotionResponseTests.AddingCommonRotationPreservesContactResponse),
		new TestCase("材料正向足迹与地表反向采样相容", PlateMotionResponseTests.ForwardFootprintsAndBackwardSamplingAgree),
		new TestCase("实际运动进入保守搬运并保留形变高程", PlateMotionResponseTests.ResolvedMotionTransportsMaterialAndRetainsDeformedElevations),
		new TestCase("共同旋转不产生应力和损伤", PlateFractureTests.SharedRotationAndUnloadedPlateDoNotFail),
		new TestCase("边界拉伸穿过板块并形成连续断裂", PlateFractureTests.OpposingLoadsProduceAContinuousFracture),
		new TestCase("窄连接集中载荷且不受板块面积门槛限制", PlateFractureTests.NarrowNeckConcentratesLoad),
		new TestCase("稀疏求解保持残差并支持取消", PlateFractureTests.SpringSolverMatchesKnownSolution),
		new TestCase("损伤随材料搬运且候选来源冻结", PlateFractureTests.DamageFollowsMaterialAndCandidatesAreImmutable),
		new TestCase("裂解提交保留地表并转移高程所有权", PlateFractureTests.FractureCommitPreservesSurfaceAndTransfersElevation),
		new TestCase("已分离的可解析碎片保留独立身份", PlateFractureTests.DetachedResolvedFragmentsRetainIdentity),
		new TestCase("材料厚度及分辨率保持受力响应尺度", PlateFractureTests.ThicknessAndResolutionControlTheMechanicalResponse),
		new TestCase("损伤候选重试和取消保持提交原子性", PlateFractureTests.CandidateDamageCommitsAtomically),
	};
}
