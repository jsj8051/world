using System.Collections.Generic;

namespace World.Tests;

internal sealed class SculptingSuite : ITestSuite
{
	public string Name => "sculpting";
	public int Order => 20;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("未发布的中间轮保留相同完整世界", SculptingBatchTests.UnpublishedRoundsKeepTheCompleteFinalWorld),
		new TestCase("中间轮取消不提交且拒绝过期完整候选", SculptingBatchTests.CanceledStateAdvanceDoesNotCommitOrStaleCandidates),
		new TestCase("雕刻模块依赖图稳定排序且可扩展", WorldSculptingTests.DependencyGraphSortsAndAllowsExtension),
		new TestCase("雕刻轮模块失败与取消不提交", WorldSculptingTests.FailureAndCancellationDoNotCommit),
		new TestCase("雕刻模块注册拒绝不完整依赖图", WorldSculptingTests.RegistrationValidationRejectsBrokenGraphs),
		new TestCase("雕刻执行计划稳定并隔离注册变更", WorldSculptingTests.PlanIsStableAndSnapshotsRegistration),
		new TestCase("雕刻会话拒绝过期候选", WorldSculptingTests.SessionRejectsStaleResult),
		new TestCase("真实雕刻状态冻结缓冲并校验输入", SculptingPlateMovementTests.StateOwnsBuffersAndRejectsInvalidData),
		new TestCase("板块移动支持零旋转、大角度与反向旋转", SculptingPlateMovementTests.ExplicitRotationsHandleZeroLargeAndNegativeAngles),
		new TestCase("板块移动跨轮累积且遵循世界轴旋转", SculptingPlateMovementTests.CommittedRoundsAccumulateWorldAxisRotations),
		new TestCase("板块移动拒绝非法计划并支持取消", SculptingPlateMovementTests.MovementRejectsBrokenPlansAndCancellation),
		new TestCase("真实生成世界可初始化雕刻并移动板块", SculptingPlateMovementTests.GeneratedWorldInitializesRealState),
		new TestCase("球面搬运解决板块重叠与空缺", SculptingSurfaceTransportTests.RotationMovesSurfaceAndResolvesOverlapAndGaps),
		new TestCase("亚格位移逐轮累积，海岸随连续岸坡迁移", SculptingSurfaceTransportTests.CoastFollowsSubCellMotion),
		new TestCase("多轮刚体搬运保留窄山脊地形", SculptingSurfaceTransportTests.RigidRotationPreservesRidgeRelief),
		new TestCase("地形改动回写后随板块运动且只应用一次", SculptingSurfaceTransportTests.ShapedElevationsFollowPlateWithoutApplyingTwice),
		new TestCase("陆陆缝合线两侧保留各自的地表", SculptingSurfaceTransportTests.ContinentalOverlapKeepsBothSides),
		new TestCase("真实张开依周围壳型形成裂谷或洋底", SculptingSurfaceTransportTests.DivergenceRespectsCrustAndElevation),
		new TestCase("纯剪切不生成新洋壳或裂谷", SculptingSurfaceTransportTests.StrikeSlipDoesNotCreateNewSurface),
		new TestCase("碰撞消耗最后一个格子后结束板块", SculptingPlateCollisionTests.CollisionCanConsumeEntirePlate),
		new TestCase("共同旋转不会消耗板块领地", SculptingPlateCollisionTests.SharedRotationHasNoCollision),
		new TestCase("连续运动不把板块切成嵌套碎块", SculptingPlateCollisionTests.RepeatedMovementKeepsPlateTerritoriesConnected),
		new TestCase("广泛碰撞且运动趋同时统一板块归属", SculptingPlateCollisionTests.CompatibleContactMergesPlateTerritories),
		new TestCase("相向慢速碰撞不合并板块", SculptingPlateCollisionTests.OpposingMotionDoesNotMergePlates),
		new TestCase("连续碰撞守恒陆壳，停撞后山根展宽", ContinentalCrustTests.CollisionConservesRockAndRootsSpreadAfterMotionStops),
		new TestCase("过厚山带跨多个邻接圈展宽并保留物源", ContinentalCrustTests.OverloadedBeltRedistributesAcrossMultipleRings),
		new TestCase("多轮演化保留大陆与低地", ContinentalCrustTests.LongRunPreservesContinentalLowlands),
		new TestCase("逐轮径流侵蚀守恒搬运并沉积", SculptingErosionTests.RunoffErodesAndDepositsWithConservedVolume),
		new TestCase("多遍侵蚀复用缓冲与每遍独立结算一致", SculptingErosionTests.PassesUseFreshFlows),
		new TestCase("先冲刷沉积物且不透支基岩", SculptingErosionTests.SedimentIsRemobilizedBeforeBedrock),
		new TestCase("侵蚀预算按构造步长换算", SculptingErosionTests.IncisionUsesTectonicDuration),
		new TestCase("洋底沉积层随板块运动并保持体积", SculptingErosionTests.SedimentOnOceanFloorMovesWithPlate),
		new TestCase("剥蚀回弹与沉积负载仅投影一次", SculptingErosionTests.UnloadingAndBurialAreProjectedOnce),
		new TestCase("封闭盆地保留泥沙且侵蚀支持取消", SculptingErosionTests.ClosedBasinRetainsSediment),
		new TestCase("侵蚀高程和降水随完整轮提交", SculptingErosionTests.CompleteRoundsPersistErosionAndClimateInput),
		new TestCase("湖盆容量变化保守转移存水且不重复结算水文年", SculptingErosionTests.ChangedLakeCapacityDisplacesStoredWaterWithoutAnotherWaterYear),
		new TestCase("新增模块状态自动提交且来源冻结", SculptingModuleStateTests.ContributionsCommitWithoutComposerChanges),
		new TestCase("均匀水汽守恒输送且无父格花纹", MoistureTransportTests.UniformWaterStaysUniformAndConserved),
		new TestCase("水汽粗细网格回分在父格内部连续变化", MoistureTransportTests.ReconstructedFieldVariesInsideParentCells),
		new TestCase("月度输运计划只读且工作缓冲互相隔离", MoistureTransportTests.PreparedPlansAndReusableBuffersAreIsolated),
		new TestCase("风场输送有限水量且降水扣账", PlanetWaterCycleTests.WindMovesFiniteWaterAndCannotCreateRain),
		new TestCase("湖泊及土壤共同满足蒸发需求后无负水汽", PlanetWaterCycleTests.LakeAndSoilExhaustDemand),
		new TestCase("有限海洋与季节反向风共用水预算", PlanetWaterCycleTests.FiniteOceanAndSeasonalWindsShareOneBudget),
		new TestCase("汇流、沿程断流与复流按月守恒", PlanetWaterCycleTests.TributariesCanDryOutAndResumeDownstream),
		new TestCase("湖泊蓄至岸缘后补给下游", PlanetWaterCycleTests.DepressionStoresWaterAndSpillsIntoItsDownstreamReach),
		new TestCase("完整轮的星球水库存与湖泊守恒", PlanetWaterCycleTests.CompleteRoundsConservePlanetInventory),
		new TestCase("完整雕刻轮重建同轮事实并逐轮提交", SculptingGenerationTests.CompleteRoundsUseOneSurfaceAndCommitInOrder),
		new TestCase("气候、水文、群系模块同属一个雕刻轮", ClimateSculptingModuleTests.DerivedModulesShareOneRound),
		new TestCase("风场几何缓存不冻结海拔与自转响应", ClimateSculptingModuleTests.CachedWindGeometryKeepsTerrainAndRotationCurrent),
	};
}
