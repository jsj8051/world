# 气候模块

本目录按领域职责组织；目录重组不改变 `World.Logic` 命名空间。

| 目录 | 职责 | 入口 |
|---|---|---|
| Temperature | 年基温、经向输热、海陆储热、沿海季节交换与温度事实 | [TemperatureModel.cs](Temperature/TemperatureModel.cs)、[MonthlyTemperatureModel.cs](Temperature/MonthlyTemperatureModel.cs) |
| Radiation | 太阳赤纬与全天平均月辐照，供温度和月度编排共用 | [MonthlyInsolation.cs](Radiation/MonthlyInsolation.cs) |
| Pressure | 月度海平面气压计算与气压事实 | [PressureFieldModel.cs](Pressure/PressureFieldModel.cs) |
| Wind | 诊断风、解析盛行风、守恒环流求解与面通量 | [DiagnosticWindModel.cs](Wind/DiagnosticWindModel.cs)、[WindField.cs](Wind/WindField.cs) |
| Precipitation | 月降水骨架、地形雨、年降水估算与降水汇总 | [MonthlyPrecipitationModel.cs](Precipitation/MonthlyPrecipitationModel.cs)、[PrecipitationModel.cs](Precipitation/PrecipitationModel.cs) |
| Ocean | 风驱表层洋流与沿岸冷暖传播 | [OceanCurrentModel.cs](Ocean/OceanCurrentModel.cs) |
| Grid | 气候网格、粗层、平滑核、纬带统计与切平面场运算 | [ClimateGrid.cs](Grid/ClimateGrid.cs)、[CoarseLayer.cs](Grid/CoarseLayer.cs) |
| Composition | 月度调用顺序、并行取消与结果装配 | [MonthlyClimate.cs](Composition/MonthlyClimate.cs) |

## 边界

- 世界气候阶段的生产入口仍是 [ClimatePipeline.cs](../Composition/ClimatePipeline.cs)；世界阶段编排不搬入领域模型目录。
- `MonthlyClimate` 只协调月度调用顺序、独立工作缓冲、并行取消和结果数组；各模块的 `AnnualSummary` 负责自己的月值汇总。
- 气压逐格热力响应使用 `当地海平面等效月温 − 同纬参考月温`；参考为当月海陆全部格子的纬带均温，经空带补齐、两遍纬向降噪和格心插值取得。暖格降压、冷格升压，不再扣除全年平均，长期区域冷热差异参与月压和年压。
- 气压路线已完成地球参数下的四步实现：逐格温差驱动热力响应、不按距海距离加权、删除人工副高东西定位，以及用 [PlanetaryPressureBackground.cs](Pressure/PlanetaryPressureBackground.cs) 替代南北不对称的固定气压表。海平面等效月温与网格几何固定时，改变海陆分布不会直接改变气压；海陆仍通过上游温度和下游风场摩擦条件起作用。`ContinentalityLengthKm`、`PressureAsymGain`、`PressureAsymSmoothKm` 仅兼容旧配置读取，不生效且不再写出。650 km 热力卷积、上采样与细层平滑继续使用。
- 连续背景是地球标定的经验闭合，代表未显式模拟的平均大尺度环流；温度响应不识别风的名称。当前验证月平均气压带、水平风带和区域季节反转，不代表显式求解了完整三维三圈环流。背景带宽、强度随自转变化的关系仍待单独标定，不使用未经验证的缩放公式；自转速度和方向继续通过现有风场科氏力求解生效。
- 季风风场专项结果见 [tests/README.md](../../../tests/README.md#季风风场实测基线2026-11-22)：三个默认 H3 res4 世界中存在局部冬离岸、夏向岸且转向 ≥120° 的岸段，但大量反转仅靠背景季移也会出现，需要区域热力响应才能达严格条件的岸长占比约 1.2–3.2%。因此尚不能将“热力机制接通”视为“广泛季风系统已验收”；诊断没有改动生产参数或添加测试覆盖入口。
- 后续固定面积、纬度与高度的破碎化实验已确认大陆与小岛的温度、气压和连续风场响应差异显著；同纬同朝向沿岸的严格反转率仍接近背景对照。超大陆比数块大陆更大的内部温压季幅，尚未形成明显更强的匹配沿岸风。受控输入、量纲和限制见 [陆块破碎化实验](../../../tests/README.md#陆块破碎化受控实验2026-11-22)，不能仅凭二元转向比例给大陆布局排序。
- 默认降水保留纬向月骨架与局部坡向修正。静态生成可选 [地形气候](../../../docs/验证-静态地形气候.md)，由 `OrographicCondensation` 依据低空月风、海拔和降水倾向构造相对成雨权重。水文层负责在各粗格的水汽总量内归一化，气候层采纳结算后的实际降水。演化入口继续使用原来的面积回分。
- 降水模型构造后只读；并行月份必须提供独立工作缓冲与输出数组。测试重放组合留在测试工程，不向生产代码加入测试专用入口。
- `Grid` 中的类型带有气候网格口径，留在气候领域；无领域语义的通用算法仍归 `scripts/Utils/`。
- 各模块可共用 `Grid` 与 `Radiation`，不要为复用复制网格或辐照公式。
- `.cs.uid` 与对应源码同目录保存，移动时必须一同迁移，保持 Godot 资源身份。

## 连续背景的计算边界

分点时以纬度 `φ` 计算：

```text
p_background = 1008 + 8 cos(2φ) + 4 cos(4φ) − 10 cos(6φ)  [hPa]
```

这是少量连续纬向模态的经验组合，系数用于地球量级与气压带拓扑，不是观测资料拟合，也不是由当地月温反推。它在南北半球对称，赤道是局部低压，副热带高压约在 25°、副极地低压约在 60°，两极为局部高压，没有纬度节点表或分段插值接缝。

季节使用 `b = tanh(PressureBeltShiftFactor × declinationRad)`，将 `sinφ` 映射到 `(sinφ − b)/(1 − b sinφ)` 后计算同一背景。映射固定两极、连续移动气压带，热带低压带中心为 `asin(b)`；默认地球倾角下约移动到 ±7°。此映射是本项目的平滑季移约定，不是空气输运方程，且不控制自转缩放。

气压带与水平风带拓扑参考 [NOAA 的全球大气环流说明](https://www.noaa.gov/jetstream/global/global-atmospheric-circulations)。[Held–Hou 原论文](https://courses.seas.harvard.edu/climate/eli/Courses/EPS281r/Sources/Hadley-cell/more/Held-Hou-1980.pdf) 的轴对称理论另有角动量、热力和能量闭合假设，本模型不据此直接外推任意自转下的带宽或强度。
