using System;
using World.Data;

namespace World.Logic;

/// <summary>冷暖、降水分别从极寒和极少递增到极热和极多。归一化为等级位置，不代表实测温度或降水量。</summary>
public static class ClimateGrades
{
	public const int Highest = (int)RainfallLevel.Extreme;
	public static int Clamp(int value) => Math.Clamp(value, 0, Highest);
	public static float Normalize(RainfallLevel level) => (int)level / (float)Highest;
}
