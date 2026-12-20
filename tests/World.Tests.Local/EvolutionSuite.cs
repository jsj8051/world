using System.Collections.Generic;

namespace World.Tests;

/// <summary>旧地质时间演化回归套件；不属于雕刻主流程，默认快速运行不执行。</summary>
internal sealed class EvolutionSuite : ITestSuite
{
	public string Name => "evolution";
	public int Order => 50;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("演化默认参数合法", EvolutionStructureTests.DefaultsAreValid),
		new TestCase("零步长被拒绝", EvolutionStructureTests.RejectsBadStepYears),
		new TestCase("密度顺序被拒绝", EvolutionStructureTests.RejectsDensityOrder),
		new TestCase("参数档含演化段", EvolutionStructureTests.JsonSuppliesEvolutionDefaults),
		new TestCase("参数档与代码默认一致", EvolutionStructureTests.JsonEvolutionMatchesCodeDefaults),
		new TestCase("非法演化参数整层拒绝", EvolutionStructureTests.InvalidJsonEvolutionIsRejectedAtomically),
		new TestCase("球面类型校验不变量", EvolutionStructureTests.SphereTypesEnforceInvariants),
		new TestCase("零步陆壳材料合法", EvolutionStructureTests.ZeroStepContinentalSlotIsValid),
		new TestCase("零步老洋壳保留年龄", EvolutionStructureTests.OldOceanSlotKeepsItsBirthTime),
		new TestCase("洋壳出生晚于当前被拒绝", EvolutionStructureTests.OceanSlotRejectsFutureBirth),
		new TestCase("负壳厚被拒绝", EvolutionStructureTests.SlotRejectsNegativeThickness),
		new TestCase("两种壳型精确覆盖宿主格", EvolutionStructureTests.TwoSlotsCoverCellExactly),
		new TestCase("覆盖不足或超额被拒绝", EvolutionStructureTests.InvalidCoverageIsRejected),
		new TestCase("负地幔库存被拒绝", EvolutionStructureTests.MantleRejectsNegativeStock),
		new TestCase("池转移账本自洽", EvolutionStructureTests.BudgetAcceptsPoolTransfer),
		new TestCase("库存恒等式失配被拒绝", EvolutionStructureTests.BudgetRejectsMantleIdentityMismatch),
		new TestCase("投影长度不一致被拒绝", EvolutionStructureTests.ProjectionRejectsLengthMismatch),
		new TestCase("零步帧对齐校验", EvolutionStructureTests.FrameValidatesAlignedZeroStep),
		new TestCase("跳转中间帧延迟生成地表", EvolutionStructureTests.FrameCanDeferSurfaceDuringSeek),
		new TestCase("帧库存不一致被拒绝", EvolutionStructureTests.FrameRejectsMantleMismatch),
		new TestCase("时钟不足一步向上取整", EvolutionStructureTests.ClockRoundsUpPartialSteps),
		new TestCase("零步搬运体积守恒", EvolutionLogicTests.ZeroStepConservesVolume),
		new TestCase("海底年龄随时间增加", EvolutionLogicTests.OceanAgeAdvancesWithTime),
		new TestCase("板块旋转并混合材料", EvolutionLogicTests.PlatesRotateAndMixMaterial),
		new TestCase("共同旋转无伪构造", EvolutionLogicTests.CommonRotationDoesNotCreateTectonics),
		new TestCase("共享格边按相对法向通量分配构造面积", EvolutionLogicTests.BoundaryFluxFollowsNormalMotion),
		new TestCase("黏性接触同速、对称与软硬不对称力平衡", EvolutionLogicTests.ViscousContactBalancesForces),
		new TestCase("碰撞增厚受局部速度求解限制", EvolutionLogicTests.CollisionOnlyUsesSolvedCompression),
		new TestCase("多子步输运保留来源帧", EvolutionLogicTests.MultiSubstepTransportKeepsSourceFrame),
		new TestCase("跨掩码字的板块仍能输运", EvolutionLogicTests.TransportSupportsPlateIdsAboveFirstMaskWord),
		new TestCase("极小材料尾量同时舍入面积和体积", EvolutionLogicTests.TransportRoundsUnderflowingSlotAsOneContribution),
		new TestCase("陆壳高阶输运局部有界且守恒", EvolutionLogicTests.LimitedTransportKeepsContinentalTracersBoundedAndConservative),
		new TestCase("大陆裂谷先减薄再破裂", EvolutionLogicTests.ContinentalRiftThinsBeforeMakingOcean),
		new TestCase("陆陆汇聚增厚抬升", EvolutionLogicTests.ContinentalCollisionThickensCrust),
		new TestCase("大陆碰撞从材料厚度生成板内山带", EvolutionLogicTests.CollisionDeformsContinentalCellsAwayFromTheContact),
		new TestCase("俯冲余量保留陆壳占地", EvolutionLogicTests.SubductionOverflowKeepsContinentalArea),
		new TestCase("混合格覆盖修正保留陆壳占地", EvolutionLogicTests.MixedCoverageCorrectionKeepsContinentalArea),
		new TestCase("混合海岸保留实际露出面积", EvolutionLogicTests.MixedCoastKeepsItsEmergentArea),
		new TestCase("库存耗尽原子回退", EvolutionLogicTests.InsufficientMantleKeepsPreviousFrame),
		new TestCase("汇聚俯冲消耗洋壳", EvolutionLogicTests.ConvergenceSubductsOceanicCrust),
		new TestCase("张裂生成新洋壳", EvolutionLogicTests.DivergenceCreatesNewOceanicCrust),
		new TestCase("边界分类识别俯冲", EvolutionLogicTests.BoundaryFieldClassifiesSubduction),
		new TestCase("陆洋汇聚形成陆弧和海沟", () => EvolutionLogicTests.SubductionFormsAnUpperArc(continentalUpper: true)),
		new TestCase("海沟只降低同格的下盘洋壳", EvolutionLogicTests.TrenchOnlyLowersTheSubductingOceanicSlot),
		new TestCase("洋洋汇聚形成岛弧和海沟", () => EvolutionLogicTests.SubductionFormsAnUpperArc(continentalUpper: false)),
		new TestCase("陆洋张裂仅在洋侧生成洋脊", () => EvolutionLogicTests.DivergenceFollowsCrustOnEachSide(continentalSide: true)),
		new TestCase("洋洋张裂生成洋脊和年轻洋壳", () => EvolutionLogicTests.DivergenceFollowsCrustOnEachSide(continentalSide: false)),
		new TestCase("表层陆壳保留在混合格上盘", EvolutionLogicTests.SurfaceCrustFollowsItsPlateInAMixedCell),
		new TestCase("重复运行确定", EvolutionLogicTests.RepeatedRunIsDeterministic),
		new TestCase("分步与跳转一致", EvolutionLogicTests.TwoStepsEqualSeekToStepTwo),
		new TestCase("取消候选计算后可从原帧重试", EvolutionLogicTests.CandidateCancellationKeepsSourceFrame),
		new TestCase("大地质步自动拆成安全构造子步", EvolutionLogicTests.OversizedStepSplitsIntoTectonicSubsteps),
	};
}
