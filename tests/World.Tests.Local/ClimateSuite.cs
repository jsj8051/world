using System.Collections.Generic;

namespace World.Tests;

internal sealed class ClimateSuite : ITestSuite
{
	public string Name => "climate";
	public int Order => 30;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("带权回分逐来源守恒并保留常量偏好", TerrainClimateTests.EachSourceRetainsItsVolume),
		new TestCase("反转来风使山脊湿侧互换且不造水", TerrainClimateTests.WindReversalSwitchesWetSlope),
		new TestCase("静态地形气候按月复现且保持地表和配置", TerrainClimateTests.SameTerrainProducesConsistentClimate),
		new TestCase("降水模型并行月份使用独立缓冲", ClimateModuleTests.SharedRainModelUsesIndependentMonthBuffers),
		new TestCase("年度汇总保留并列规则和标量风速", ClimateModuleTests.AnnualSummariesPreserveTiesAndScalarWindSpeed),
		new TestCase("生物群系使用温度、降水及当地季节", BiomeClassifierTests.ClassifiesRepresentativeClimatesAndSeasonality),
		new TestCase("存档洋流与温度降水共用唯一冷暖源", ClimateSculptingModuleTests.SingleCoastalWarmthSourceIsAdopted),
		new TestCase("气候重复运行逐位一致且无跨轮状态", ClimateSculptingModuleTests.RepeatedRunsHaveNoCrossRoundState),
		new TestCase("纬向输送守恒且保留局地温差", TemperatureTransportTests.MeridionalExchangeConservesBackgroundAndLocalRelief),
		new TestCase("洋流内陆传播按距离衰减且与格序无关", TemperatureTransportTests.CoastalWarmthUsesDistanceAndNotCellOrder),
		new TestCase("恒星倍率一致驱动年基温和月季节异常", TemperatureTransportTests.StellarMultiplierScalesSeasonsWithoutDoubleMeanHeating),
		new TestCase("海陆自身储热与沿海交换独立", SurfaceHeatTests.SurfaceStorageAndCoastalExchangeAreIndependent),
		new TestCase("温度不受气压专用设置影响且不输出退役字段", SurfaceHeatTests.TemperatureIgnoresPressureOnlySettings),
		new TestCase("年基温随纬度下降", ClimateTests.LatitudeCoolsTowardPoles),
		new TestCase("零倾角无季节", ClimateTests.ZeroObliquityRemovesSeasons),
		new TestCase("南北半球季节反相", ClimateTests.ObliquityFlipsHemispheres),
		new TestCase("全天平均辐照包含极昼极夜", ClimateTests.DailyInsolationIncludesPolarDayAndNight),
		new TestCase("月度热响应跨年连续", ClimateTests.MonthlyHeatResponseClosesAcrossNewYear),
		new TestCase("高纬内陆夏温合理且海洋峰值更晚", ClimateTests.HighLatitudeInteriorHasModerateSummerAndEarlierPeak),
		new TestCase("气压随季节海陆反转", ClimateTests.PressureFlipsLandSeaSign),
		new TestCase("逐格气压响应跟随同纬冷热位置交换", PressureResponseTests.PressureFollowsLocalTemperatureWhenLocationsSwap),
		new TestCase("纯海洋纬带保留局地热力气压响应", PressureResponseTests.OceanTemperatureDifferencesProducePressureResponse),
		new TestCase("整带同步增温不改变区域气压响应", PressureResponseTests.UniformWarmingDoesNotChangeRegionalPressure),
		new TestCase("长期区域温差保留在月压和年压中", PressureResponseTests.PersistentRegionalTemperatureSurvivesAnnualMean),
		new TestCase("气压热力响应不依赖海岸距离和海陆标签", PressureResponseTests.ThermalResponseDoesNotDependOnCoastDistance),
		new TestCase("旧气压距海参数可读但失效且不再导出", PressureResponseTests.RetiredCoastDistanceSettingRemainsReadable),
		new TestCase("均匀月温不沿海岸生成人工高压中心", PressureResponseTests.UniformTemperatureDoesNotCreateCoastalPressureCenters),
		new TestCase("气压结构随温差沿经度平移", PressureResponseTests.PressureFollowsLongitudeShiftOfTemperature),
		new TestCase("旧副高定位参数可读但失效且不再导出", PressureResponseTests.RetiredAsymmetrySettingsRemainReadable),
		new TestCase("气压中心落在大陆内部", ClimateTests.PressureCenterSitsInland),
		new TestCase("连续背景南北对称且气压带交替", PlanetaryPressureTests.EquinoctialBackgroundIsSymmetricWithAlternatingBelts),
		new TestCase("背景季移镜像且极区连续光滑", PlanetaryPressureTests.SeasonalMigrationMirrorsHemispheresAndIsSmoothAtPoles),
		new TestCase("生产气压采用连续背景及月太阳赤纬", PlanetaryPressureTests.PressureFieldUsesContinuousBackgroundAndSolarSeason),
		new TestCase("自转通过风场闭合响应且不伪造背景缩放", PlanetaryPressureTests.WindRespondsToRotationWithoutInventedBackgroundScaling),
		new TestCase("季风反转诊断排除静风、反季节和纯沿岸转向", MonsoonWindMetricsTests.ReversalRequiresNonCalmWinterOffshoreAndSummerOnshore),
		new TestCase("季风诊断按半球取季节并先平均矢量", MonsoonWindMetricsTests.SeasonsFollowHemisphereAndAverageVectors),
		new TestCase("受控地形破碎化精确保持面积纬度和高度", ControlledClimateGridTests.FragmentationPreservesAreaLatitudeAndRelief),
		new TestCase("摩擦解在赤道顺梯度", ClimateTests.FrictionSolutionFollowsPressureAtEquator),
		new TestCase("摩擦偏转角随纬度连续", ClimateTests.FrictionTurnsWithLatitude),
		new TestCase("风带从气压梯度涌现", ClimateTests.WindBandsEmergeFromPressure),
		new TestCase("三套风按摩擦单调", ClimateTests.ThreeWindSetsFollowFrictionOrder),
		new TestCase("年均风速是标量均值", ClimateTests.AnnualSpeedIsScalarMean),
		new TestCase("年降水 = Σ 月", ClimateTests.AnnualPrecipIsMonthlySum),
		new TestCase("ITCZ 随太阳北移", ClimateTests.ItczFollowsTheSun),
		new TestCase("内陆季节摆幅大于海岸", ClimateTests.InteriorHasLargerSeasonalSwing),
		new TestCase("纬度剖面没有台阶", ClimateTests.NoLatitudeRingsInTemperature),
		new TestCase("赤道没有温度台阶", ClimateTests.NoEquatorialStepInTemperature),
		new TestCase("风场切向且有界", ClimateTests.WindIsTangentAndBounded),
		new TestCase("洋流只在海上且切向", ClimateTests.OceanCurrentsStayInTheOcean),
		new TestCase("洋流热启动按原格序清零陆地", ClimateTests.OceanWarmStartResetsLandInGridOrder),
		new TestCase("湿润降温", ClimateTests.WetCoolingLowersTemperature),
		new TestCase("降水估计向内陆衰减", ClimateTests.CoastFactorDecaysInland),
	};
}
