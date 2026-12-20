namespace World.Data;

/// <summary>
/// ② 气候阶段配置：行星几何 + 年基温曲线 + 月度气候 + 洋流四组旋钮。
///
/// 数值口径 = 既有气候链的标定值，单位写在各属性上；
/// 每个旋钮都对应公式里的一处显式常数，没有隐式魔数（物理常数留在 <see cref="Thermal"/>）。
///
/// @example
/// <code>
/// var spec = new ClimateSpec { ObliquityDeg = 0f };   // 零倾角 ⇒ 无季节、无季风
/// var spec2 = new ClimateSpec { Insolation = 0.8f };  // 近恒星 ⇒ 全球升温且温差缩小
/// </code>
/// </summary>
public sealed class ClimateSpec
{
	// 行星 / 几何

	/// <summary>一年内的等长气候采样数，默认 12。</summary>
	public int Months { get; set; } = 12;

	/// <summary>转轴倾角（°）：决定太阳直射点摆幅 ±倾角，是季节与季风的唯一来源。出厂 23.44（地球）。</summary>
	public float ObliquityDeg { get; set; } = 23.44f;

	/// <summary>自转速度（相对地球 24h = 1）：控制风场科氏力；背景气压带宽度和强度暂按地球标定。</summary>
	public float RotationSpeed { get; set; } = 1.0f;

	/// <summary>自转方向：true = 自西向东（地球式），false = 逆转（金星式，风带镜像）。</summary>
	public bool Prograde { get; set; } = true;

	/// <summary>恒星辐照度倍率（1 = 地球 1 AU；接收能量 ∝ 1/d²）：0.8 AU ≈ 1.56 倍。</summary>
	public float Insolation { get; set; } = 1.0f;

	/// <summary>海拔递减率（°C/km）：出厂 6.0 沿用既有标定，不是地球对流层实测的 ~6.5。</summary>
	public float LapseRateCPerKm { get; set; } = 6.0f;

	// 年基温（纬度曲线，无季节项）

	/// <summary>赤道纬度基准的升温幅度（°C）：`baseT = 本值·cos^纬度指数 − 极地冷值`。</summary>
	public float EquatorBaseC { get; set; } = 52f;

	/// <summary>极地纬度基准（°C；cos→0 时 baseT 收敛到它）。</summary>
	public float PolarBaseC { get; set; } = -22f;

	/// <summary>纬度衰减指数：&gt;1 让高纬降温更快（出厂 1.1 → 赤道 +30、极地 −22）。</summary>
	public float LatitudeExponent { get; set; } = 1.1f;

	/// <summary>倾角对高纬年均温的降温幅度（°C）：|lat|&gt;45° 起线性生效，90° 满幅。</summary>
	public float TiltCoolingC { get; set; } = 25f;

	/// <summary>辐照度偏离 1 AU 时的全球平移幅度（°C/倍率）。</summary>
	public float InsolationGlobalC { get; set; } = 24f;

	/// <summary>辐照度偏离时额外的赤道加权幅度（°C/倍率，权重 cos lat）——近恒星时温差增大。</summary>
	public float InsolationLatitudeC { get; set; } = 12f;

	/// <summary>等面积纬向隐式扩散系数（无量纲）；0 关闭，默认 0.08，只输送背景温度。</summary>
	public float MeridionalHeatDiffusivity { get; set; } = 0.08f;

	/// <summary>洋流对沿岸气温的修幅（°C，冷暖 × 强度 满值时；旧链 ±5）。</summary>
	public float OceanCurrentWarmthC { get; set; } = 5f;

	// 月温度（辐照 + 热惯性 + 反照率）

	/// <summary>归一化日平均辐照异常为 0.20 时的平衡温差（°C），热惯性会削弱实际摆幅。</summary>
	public float SeasonalBaseC { get; set; } = 25f;

	/// <summary>海洋有效储热响应时间（月），控制自然产生的振幅和滞后。</summary>
	public float OceanThermalTimeMonths { get; set; } = 4f;

	/// <summary>陆地有效储热响应时间（月），不随距海距离变化。</summary>
	public float LandThermalTimeMonths { get; set; } = 1f;

	/// <summary>沿岸陆格与同纬度参考海洋季节状态的交换速率（月⁻¹）。</summary>
	public float CoastalHeatExchangePerMonth { get; set; } = 2f;

	/// <summary>海陆季节交换率向内陆指数衰减的长度（km）；非正值关闭交换。</summary>
	public float CoastalHeatExchangeLengthKm { get; set; } = 500f;

	// 兼容旧参数档；距海权重已移除，读取后不保留、不再写出。
	[System.Obsolete("气压热力响应不再按距海距离加权。")]
	[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
	public float ContinentalityLengthKm { get => 0f; set { } }

	/// <summary>反照率降温标定（°C），地表反照率乘带热惯性的辐照，冰覆盖增量乘当月辐照。</summary>
	public float AlbedoCoolingC { get; set; } = 10f;

	/// <summary>海洋反照率（吸收多，反射损失小）。</summary>
	public float AlbedoOcean { get; set; } = 0.06f;

	/// <summary>陆地默认反照率。</summary>
	public float AlbedoLand { get; set; } = 0.15f;

	/// <summary>高山积雪反照率（归一化海拔 &gt; <see cref="AlpineElevNorm"/> 的陆地）。</summary>
	public float AlbedoSnow { get; set; } = 0.45f;

	/// <summary>极地冰盖反照率（冰雪覆盖满格时；冰的覆盖比例由月温度决定，不由纬度决定）。</summary>
	public float AlbedoIceCap { get; set; } = 0.65f;

	/// <summary>开始结冰的月温度（°C）：高于它无冰。</summary>
	public float IceMeltC { get; set; } = 0f;

	/// <summary>完全结冰的月温度（°C）：低于它冰比例 = 1，中间平滑过渡（避免纬度圈上的硬边）。</summary>
	public float IceFullC { get; set; } = -8f;

	/// <summary>高山判据的归一化海拔阈值（0 = 海平面、1 = 本世界最高点）。</summary>
	public float AlpineElevNorm { get; set; } = 0.5f;

	// 湿润降温（温度 → 风 → 降水 → 温度 的唯一闭环）

	/// <summary>湿润降温系数（°C/mm 年降水）：1000 mm ≈ −4°C 量级。</summary>
	public float WetCoolingCPerMm { get; set; } = 0.004f;

	/// <summary>负反馈增益：修正量 = `k·P/(1+本值)`，自我抑制 30% 防止过冷。</summary>
	public float WetCoolingFeedback { get; set; } = 0.3f;

	// 气压（诊断场：纬向背景 + 逐格热力响应）

	/// <summary>逐格相对同纬参考温差 → 气压响应的增益（hPa/°C）：暖格减压、冷格加压。</summary>
	public float PressureThermalGain { get; set; } = 1.2f;

	/// <summary>热力异常的长波平滑尺度（km）：让异常铺满一块大陆，而不是只贴海岸一条带。</summary>
	public float PressureThermalSmoothKm { get; set; } = 650f;

	// 兼容旧参数档；人工副高定位已移除，读取后不保留、不再写出。
	[System.Obsolete("气压不再使用人工副高东西定位项。")]
	[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
	public float PressureAsymGain { get => 0f; set { } }

	[System.Obsolete("人工副高定位专用的平滑核已移除。")]
	[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
	public float PressureAsymSmoothKm { get => 0f; set { } }

	/// <summary>太阳赤纬到背景季移坐标的比例；0.3 对应地球热带低压带中心约 ±7°，
	/// 移动在极区平滑收束。当地温度只驱动区域响应，不用于移动整条背景场。</summary>
	public float PressureBeltShiftFactor { get; set; } = 0.3f;

	// 风（气压 → 摩擦定常解；三套闭合共用同一梯度）

	/// <summary>海面线性摩擦系数 r（s⁻¹）：越小越接近地转风、风速越大；陆上乘 <see cref="FrictionLandFactor"/>。</summary>
	public float FrictionSurface { get; set; } = 4e-5f;

	/// <summary>陆地摩擦倍数：陆上风速更小、风向更偏向低压。</summary>
	public float FrictionLandFactor { get; set; } = 2f;

	/// <summary>低空风摩擦倍数（乘海面 r）：水汽输送层，摩擦小于地面。</summary>
	public float FrictionLowFactor { get; set; } = 0.5f;

	[System.Obsolete("守恒风已默认启用。")]
	[System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
	public bool UseConservativeLowWind { get => false; set { } }

	/// <summary>自由低层风摩擦倍数（乘海面 r）：洋流风应力层，三套里摩擦最小。</summary>
	public float FrictionFreeFactor { get; set; } = 0.3f;

	/// <summary>显示风速软饱和的特征风速（m/s）：`1 − exp(−|v| / 本值)`。</summary>
	public float WindSpeedRefMs { get; set; } = 12f;

	/// <summary>同纬度参考分桶数（36 = 5° 一带），用于计算逐格月温相对海陆全部格子均温的差异。</summary>
	public int LatitudeBuckets { get; set; } = 36;

	// 水汽 / 降水

	/// <summary>月降水骨架的全球底值（mm/月；极地 / 副极地的少雨底）。</summary>
	public float PrecipBaseMmPerMonth { get; set; } = 30f;

	/// <summary>月 ITCZ 带峰值（mm/月）：赤道辐合带的对流降水。</summary>
	public float PrecipItczMmPerMonth { get; set; } = 235f;

	/// <summary>月极锋带峰值（mm/月，60° 附近）。</summary>
	public float PrecipPolarFrontMmPerMonth { get; set; } = 100f;

	/// <summary>副热带高压下沉带的降水压制强度 ∈[0,1]（0 = 无压制，1 = 压到零）。</summary>
	public float PrecipSubtropicalSuppression { get; set; } = 0.85f;

	/// <summary>降水噪声幅度（相对量，±）：只作小扰动，不得盖过风带/雨影信号。</summary>
	public float PrecipNoiseAmount { get; set; } = 0.12f;

	/// <summary>降水噪声基波长（km）。</summary>
	public float PrecipNoiseWavelengthKm { get; set; } = 4000f;

	/// <summary>地形雨影增益：`1 + clamp(风·∇h × 本值, −0.65, +0.65)`（迎风增雨 / 背风减雨）。</summary>
	public float OrographicGain { get; set; } = 0.5f;

	// 洋流（流函数法）

	/// <summary>流函数求解的基准迭代次数（按网格规模自动放大）。</summary>
	public int OceanIterations { get; set; } = 300;

	/// <summary>SOR 松弛因子（1.7 时收敛比 Gauss-Seidel 快 3–5 倍）。</summary>
	public float OceanSorOmega { get; set; } = 1.7f;

	/// <summary>科里奥利 β 效应强度（Sverdrup：ψ ∝ curl/β；0 = 关断）。</summary>
	public float OceanBetaScale { get; set; } = 1f;

	/// <summary>热成风（温度梯度驱动）在风应力旋度里的权重。</summary>
	public float OceanThermalWindWeight { get; set; } = 0.15f;

	/// <summary>流函数梯度 → 洋流强度的增益（越大越容易达到满强度）。</summary>
	public float OceanStrengthGain { get; set; } = 8f;

	/// <summary>复制全部公开可写属性到 <paramref name="target"/>（不动实例身份）。</summary>
	public void CopyTo(ClimateSpec target) => SpecCopy.CopyProperties(this, target);
}
