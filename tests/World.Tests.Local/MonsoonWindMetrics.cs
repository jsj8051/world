using System;
using Godot;

namespace World.Tests;

/// <summary>诊断月平均风的季节反转；阈值是游戏显示量口径，不是物理风速的气候定义。</summary>
static class MonsoonWindMetrics
{
	internal const double MinimumSeasonalSpeed = 0.05;
	internal const double MinimumCoastNormalSpeed = 0.02;
	internal const double MinimumTurnDegrees = 120.0;

	internal sealed record Season(float WinterSpeed, float SummerSpeed, float WinterInward, float SummerInward,
		double? TurnDegrees, bool Active, bool DirectionReversed, bool CoastNormalReversed, bool StrictReversal);

	internal static Season Measure(Vector3 winter, Vector3 summer, Vector3 inward)
	{
		float winterSpeed = winter.Length(), summerSpeed = summer.Length();
		float winterInward = winter.Dot(inward), summerInward = summer.Dot(inward);
		bool active = winterSpeed >= MinimumSeasonalSpeed && summerSpeed >= MinimumSeasonalSpeed;
		double? angle = active ? Math.Acos(Math.Clamp(winter.Dot(summer) / (double)(winterSpeed * summerSpeed), -1, 1))
			* 180.0 / Math.PI : null;
		bool directionReversed = angle >= MinimumTurnDegrees;
		bool normalReversed = winterInward < -MinimumCoastNormalSpeed && summerInward > MinimumCoastNormalSpeed;
		return new Season(winterSpeed, summerSpeed, winterInward, summerInward, angle, active,
			directionReversed, normalReversed, active && directionReversed && normalReversed);
	}

	internal static Vector3 SeasonalMean(Vector3[][] monthly, int coast, bool northernHemisphere, bool summer)
	{
		bool useJuneJulyAugust = northernHemisphere == summer;
		return useJuneJulyAugust ? (monthly[5][coast] + monthly[6][coast] + monthly[7][coast]) / 3f
			: (monthly[11][coast] + monthly[0][coast] + monthly[1][coast]) / 3f;
	}
}
