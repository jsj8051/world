using System;
using World.Data;

namespace World.Logic;

/// <summary>
/// 年基温：纬度背景与经向热输送 + 倾角/辐照修正 + 沿岸洋流 + 海拔递减。
/// <para>这是月度温度公式的 base 项（无季节），年均温由 12 个月的均值涌现，不由本类直接给出。
/// 曲线标定：赤道 ≈ +30 °C、极地 ≈ −22 °C（<c>52·cos^1.1 − 22</c>），先保证"赤道热、两极冷"的量级。</para>
/// <para>纬向背景在等面积带上做保守的隐式扩散，不代表逐格大气/海洋热平流；
/// 海拔和沿岸异常在输送之后叠加，不参与平滑。</para>
/// <para>用法：<c>new TemperatureModel().Compute(grid, spec, ocean.BuildCoastalWarmth(grid))</c>，
/// 结果读 <c>AnnualC</c>。</para>
/// </summary>
public sealed class TemperatureModel
{
	/// <summary>逐格年基温（°C；与 <c>grid.Dirs</c> 逐位对齐）。</summary>
	public float[] AnnualC { get; private set; } = Array.Empty<float>();

	/// <summary>计算年基温；<paramref name="coastalWarmth"/> 来自 <see cref="OceanCurrentModel.BuildCoastalWarmth"/>。</summary>
	public void Compute(ClimateGrid grid, ClimateSpec spec, float[] coastalWarmth)
	{
		if (grid == null) throw new ArgumentNullException(nameof(grid));
		if (spec == null) throw new ArgumentNullException(nameof(spec));

		int n = grid.Count;
		AnnualC = new float[n];

		var transport = spec.MeridionalHeatDiffusivity > 0f ? new MeridionalHeatTransport(spec) : null;

		for (int i = 0; i < n; i++)
		{
			float latRad = grid.LatRad(i);
			float t = BackgroundC(latRad, spec) + (transport?.CorrectionC(latRad) ?? 0f);

			if (coastalWarmth != null) t += coastalWarmth[i] * spec.OceanCurrentWarmthC;

			// 只对海平面以上递减：海底深度不影响气温。
			t -= spec.LapseRateCPerKm * (MathF.Max(0f, grid.HeightM[i]) * 1e-3f);

			AnnualC[i] = t;
		}
	}

	internal static float BackgroundC(float latitudeRad, ClimateSpec spec)
	{
		float cosLatitude = MathF.Max(0f, MathF.Cos(latitudeRad));
		float temperature = spec.EquatorBaseC * MathF.Pow(cosLatitude, spec.LatitudeExponent) + spec.PolarBaseC;
		float highLatitude = MathF.Max(0f, MathF.Abs(latitudeRad * 180f / MathF.PI) - 45f) / 45f;
		if (MathF.Abs(spec.ObliquityDeg - 23.4f) > 0.5f)
			temperature -= highLatitude * (spec.ObliquityDeg - 23.4f) / 46.6f * spec.TiltCoolingC;
		return temperature + (spec.Insolation - 1f) * (spec.InsolationGlobalC + spec.InsolationLatitudeC * cosLatitude);
	}

	/// <summary>
	/// 湿润降温闭环（温度 → 风 → 降水 → 温度）：<c>T = T₀ − k·P/(1+g)</c>，一步解析收敛。
	/// 降水多 = 蒸发强 + 云反照率高 ⇒ 湿润区更凉（亚马逊 vs 撒哈拉同纬度差 2–4 °C）；
	/// 负反馈自我抑制由 <c>1+g</c> 承担（凉 → 海陆温差小 → 风弱 → 雨少 → 凉得少）。
	/// <para>必须作用在月温度公式的 base 上、且在月循环之前，否则月度场读不到修正。</para>
	/// </summary>
	public static void ApplyWetCooling(float[] annualBaseC, float[] annualPrecipMm, ClimateSpec spec)
	{
		if (annualBaseC == null) throw new ArgumentNullException(nameof(annualBaseC));
		if (annualPrecipMm == null || annualPrecipMm.Length != annualBaseC.Length) return;
		float k = spec.WetCoolingCPerMm / (1f + spec.WetCoolingFeedback);

		for (int i = 0; i < annualBaseC.Length; i++)
			if (annualPrecipMm[i] > 0f)
				annualBaseC[i] -= k * annualPrecipMm[i];
	}
}
