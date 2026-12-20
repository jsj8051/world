using System.Collections.Generic;

namespace World.Tests;

internal sealed class MapSuite : ITestSuite
{
	public string Name => "map";
	public int Order => 60;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("地图清单接受头信息而不冒充完整校验", MapManifestTests.ManifestAcceptsHeaderWithoutDirectory),
		new TestCase("地图清单拒绝未知格式", MapManifestTests.ManifestRejectsUnknownFormat),
		new TestCase("地图清单拒绝不支持版本", MapManifestTests.ManifestRejectsUnsupportedVersion),
		new TestCase("数据块描述复制形状并校验字节数", MapManifestTests.DescriptorCopiesShapeAndChecksByteLength),
		new TestCase("完整布局拒绝缺少必要块", MapManifestTests.ManifestLayoutRejectsMissingRequiredBlocks),
		new TestCase("地图清单拒绝重复块", MapManifestTests.ManifestRejectsDuplicateDescriptors),
		new TestCase("不支持探测结果必须带问题", MapManifestTests.ProbeRequiresIssueForUnsupportedResults),
		new TestCase("气候结构拒绝错误长度", MapClimateTests.RejectsWrongLengths),
		new TestCase("气候结构拒绝越界数值", MapClimateTests.RejectsOutOfRangeValues),
		new TestCase("气候结构拒绝非法向量", MapClimateTests.RejectsInvalidVectors),
		new TestCase("气候结构冻结缓冲并保留浮点位", MapClimateTests.ClonesBuffersAndPreservesFloatBits),
		new TestCase("表层结构冻结输入与返回副本", MapGeologyTests.SurfaceFreezesInputAndReturnedCopies),
		new TestCase("投影表层保留全部事实与空年龄", MapGeologyTests.ProjectedSurfacePreservesAllFactsAndNullAge),
		new TestCase("表层拒绝缺组、错形状与未知壳型", MapGeologyTests.SurfaceRejectsMissingGroupMembersShapesAndUnknownCrust),
		new TestCase("表层拒绝越界事实与运动不一致", MapGeologyTests.SurfaceRejectsOutOfRangeFactsAndMotionMismatch),
		new TestCase("可空地质列校验掩码与有效值", MapGeologyTests.NullableGeologyColumnsValidateMasksAndActiveValues),
		new TestCase("构造结构保留顺序且允许省种子移动", MapGeologyTests.TectonicsPreservesOrderingAndAllowsMovedProvinceSeed),
		new TestCase("构造结构拒绝板块与省引用越界", MapGeologyTests.TectonicsRejectsPlateAndProvinceReferences),
		new TestCase("构造结构拒绝错配边界对与CSR", MapGeologyTests.TectonicsRejectsMalformedBoundaryPairsAndCsr),
		new TestCase("边界场保留分类与带符号物理速度", MapGeologyTests.BoundaryFieldsRetainClassificationsAndSignedPhysicalSpeeds),
		new TestCase("构造影响保留空通道与缺源语义", MapGeologyTests.InfluenceChannelsPreserveEmptyAndMissingSourceSemantics),
		new TestCase("构造影响拒绝不完整或非法结构", MapGeologyTests.InfluenceChannelsRejectIncompleteOrInvalidStructures),
		new TestCase("地质线码按语义映射并拒绝未知值", MapGeologyTests.GeologyWireMappingsUseSemanticCodesAndRejectUnknowns),
		new TestCase("快照缓冲拥有自身数据并保留浮点位", MapCoreStructureTests.BuffersOwnTheirValuesAndKeepFloatBits),
		new TestCase("结构错误保留位置与下标", MapCoreStructureTests.StructuralErrorsKeepTheirLocationAndIndex),
		new TestCase("网格拒绝重复ID且不重新枚举", MapCoreStructureTests.GridRejectsDuplicateIdentitiesWithoutEnumeration),
		new TestCase("地形校验掩码与海平面", MapCoreStructureTests.TerrainValidatesMasksAndSeaLevel),
		new TestCase("地形保留无来源距离哨兵", MapCoreStructureTests.TerrainKeepsAbsentDistanceSources),
		new TestCase("查询标签与距离必须一致", MapCoreStructureTests.QueryLabelsAndDistancesMustAgree),
		new TestCase("图结构拒绝环与非法链接", MapCoreStructureTests.GraphStructureRejectsCyclesAndInvalidLinks),
		new TestCase("原生网格保持文件序并拒绝非法格", MapCoreStructureTests.NativeGridKeepsFileOrderAndRejectsInvalidCells),
		new TestCase("最小水文结构合法", MapHydrologyTests.MinimalHydrologyValidates),
		new TestCase("水文支流拓扑累加保留原高程顺序", HydrologyRoutingTests.AccumulationRetainsHeightOrderedSums),
		new TestCase("同轮路由复用保持累积并拒绝其他地形", HydrologyRoutingTests.SharedRoutingPreservesWeightedFlowAndRejectsAnotherSurface),
		new TestCase("仅从海岸填洼与全海格填洼结果一致", HydrologyRoutingTests.CoastalFloodMatchesAllOceanSeeds),
		new TestCase("河流显示按年均流量与旧图汇水面积分级", RiverDisplayHierarchyTests.MeanFlowAndLegacyCatchmentDefineFourGrades),
		new TestCase("河流显示等级沿下游连续传递", RiverDisplayHierarchyTests.DownstreamInheritsGradeAcrossDryGapsAndConfluences),
		new TestCase("细支流与大河线宽可区分", RiverDisplayHierarchyTests.SymbolWidthsSeparateSmallStreamsFromLargeRivers),
		new TestCase("原始洼地与路由流域命名空间分离", MapHydrologyTests.RawDepressionsStaySeparateFromRoutedBasins),
		new TestCase("湖泊保留无溢口标记", MapHydrologyTests.LakeLayersPreserveNoRimMarker),
		new TestCase("水文拒绝错误长度", MapHydrologyTests.HydrologyRejectsWrongLengths),
		new TestCase("水文拒绝循环", MapHydrologyTests.HydrologyRejectsCycles),
		new TestCase("水文拒绝错配河线与引用", MapHydrologyTests.HydrologyRejectsMalformedLinesAndReferences),
		new TestCase("生成世界经快照往返保持一致", MapRoundTripTests.GeneratedWorldRoundTripsThroughSnapshot),
		new TestCase("地图包写入读出保持事实", MapRoundTripTests.PackageWriteReadPreservesFacts),
		new TestCase("地图包拒绝缺失与损坏文件", MapRoundTripTests.PackageRejectsMissingAndCorruptFiles),
	};
}
