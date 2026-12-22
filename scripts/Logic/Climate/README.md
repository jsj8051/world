# 分级生态气候

[StaticWorldGenerator](../Composition/StaticWorldGenerator.cs) 在任务开始前由[气候领域](ClimateAlgorithms.cs)分别绑定分区与环流。地形定形后，[ClimateResult](../Composition/ClimateResult.cs) 调用已选实现。[ClimateFacts](ClimateFacts.cs) 按网格格序提供四项等级。汇流只依赖地形、这些等级和最终路由。水文完成后按干陆范围分类，[EnvironmentView](../Composition/EnvironmentView.cs) 再将地貌、气候和分类组合为 [CellEnvironment](../../Data/CellEnvironment.cs) 查询。读档直接恢复七列保存值。

| 实现 | 输出 |
|---|---|
| [TerrainRegions](../Geology/TerrainRegions.cs) | 地貌与五级陆地海拔，另保留河道和渲染所需的连续高差 |
| [RegionalGeography](Normals/RegionalGeography.cs) | 区域陆地覆盖率和大陆内侧方向 |
| [BackgroundWind](Wind/BackgroundWind.cs) | 由真实纬度和自转计算背景风。雨影取无季节偏移的风，风图层按月移动风带 |
| [RegionalClimateModel](RegionalClimateModel.cs) | 七级气温、七级降水、冬夏温差和雨季 |
| [LatitudeClimateModel](LatitudeClimateModel.cs) | 选择 `latitude` 时按纬度、相对海拔和内陆程度计算相同的四项等级。与默认 `regional` 并存，分区不构建区域场 |
| [MonthlyClimateGrades](MonthlyClimateGrades.cs) | 从全年等级和当地季节按需推导月温、月雨。与流量查询仅共用[季节相位](../../Data/Constants/Planet/SeasonalCycle.cs) |
| [KoppenRegions](../Biomes/KoppenRegions.cs) | 陆地的 18 种柯本生态气候 |
| [RegionalRunoff](../Hydrology/RegionalRunoff.cs) | 依降水等级估算径流，一次汇流后得到年内丰枯变化 |
| [ICirculation](ICirculation.cs) 与 [RegionalCirculation](RegionalCirculation.cs) | 世界通过只读接口按需取得各层逐月风矢量、年均风速和洋流。`regional` 复用区域地理，`zonal` 仅使用背景风带与纬向洋流。导入时依据查看规则和已保存的环境、行星参数按需重建 |

[查询规则](../Final/EnvironmentRules.cs)经 `WorldFacts.Rules` 读取。月份 0 取年值，1 至 12 取月值，其他值报错。父格陆地比例按陆格数除以总格数计算。分辨率不超过 2 时直接使用原格序。

生成参数见 [ClimateSpec](../../Data/Spec/ClimateSpec.cs)。规则、局限与测试见[分级地图设计](../../../docs/设计-气候链（月温度·风·洋流）.md)。
