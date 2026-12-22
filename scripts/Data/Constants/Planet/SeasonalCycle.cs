using System;

namespace World.Data;

/// <summary>月份 1 至 12 的季节相位，北半球七月为 +1，南半球反相。年值由各领域单独处理。</summary>
internal static class SeasonalCycle
{
	internal const int Months = 12;
	internal static int Validate(int month) => month is >= 0 and <= Months
		? month : throw new ArgumentOutOfRangeException(nameof(month), "0 表示全年，1 至 12 表示月份");

	internal static float SummerPhase(int month, bool northern)
	{
		if (month is < 1 or > Months) throw new ArgumentOutOfRangeException(nameof(month));
		ReadOnlySpan<float> phase = [-1, -0.87f, -0.5f, 0, 0.5f, 0.87f, 1, 0.87f, 0.5f, 0, -0.5f, -0.87f];
		return northern ? phase[month - 1] : -phase[month - 1];
	}
}
