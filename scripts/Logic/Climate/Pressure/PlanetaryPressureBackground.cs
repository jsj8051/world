using System;

namespace World.Logic;

/// <summary>
/// 地球标定的月平均行星环流背景：用连续偶次纬向模态表达交替气压带。
/// 系数是经验闭合，不由当地温度推导，也不代表显式求解了三维环流。
/// 自转改变带宽和强度的关系尚未标定；本背景不对自转速度作经验缩放。
/// </summary>
internal readonly struct PlanetaryPressureBackground
{
	const double PressureOffsetHpa = 1008.0;
	const double MeridionalModeHpa = 8.0;
	const double MidlatitudeModeHpa = 4.0;
	const double AlternatingBeltModeHpa = 10.0;

	readonly double _seasonalBias;

	/// <param name="seasonalDisplacementRad">太阳赤纬乘气压季移系数，单位弧度。</param>
	internal PlanetaryPressureBackground(double seasonalDisplacementRad)
	{
		// 在 sin(纬度) 上平滑移动坐标：固定两极，避免刚性平移后在极区截断。
		_seasonalBias = Math.Tanh(seasonalDisplacementRad);
	}

	/// <summary>当月热带低压带中心纬度（度）；季移在极区逐渐收束，不是整条廓线刚性平移。</summary>
	internal double TropicalTroughLatitudeDeg => Math.Asin(_seasonalBias) * 180.0 / Math.PI;

	internal double EvaluateHpa(double latitudeRad)
	{
		double sinLatitude = Math.Sin(latitudeRad);
		double referenceSinLatitude = sinLatitude <= -1.0 ? -1.0 : sinLatitude >= 1.0 ? 1.0
			: (sinLatitude - _seasonalBias) / (1.0 - sinLatitude * _seasonalBias);
		double squared = referenceSinLatitude * referenceSinLatitude;
		// cos(2φ)、cos(4φ)、cos(6φ) 的等价多项式；避免反三角函数和分段插值。
		double secondMode = 1.0 - 2.0 * squared;
		double fourthMode = 1.0 + squared * (-8.0 + 8.0 * squared);
		double sixthMode = 1.0 + squared * (-18.0 + squared * (48.0 - 32.0 * squared));
		return PressureOffsetHpa + MeridionalModeHpa * secondMode + MidlatitudeModeHpa * fourthMode
			- AlternatingBeltModeHpa * sixthMode;
	}
}
