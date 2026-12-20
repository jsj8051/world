using System;
using System.Collections.Generic;

namespace World.Utils;

internal static class WeightedQuantile
{
	/// <summary>原地按值排序，返回累计权重达到给定比例的第一个值。无正权重时返回空。</summary>
	internal static double? InPlace(List<(double Value, double Weight)> samples, double fraction)
	{
		if (!(fraction >= 0 && fraction <= 1)) throw new ArgumentOutOfRangeException(nameof(fraction));
		double total = 0;
		foreach (var item in samples)
		{
			if (!double.IsFinite(item.Value) || !double.IsFinite(item.Weight) || item.Weight < 0)
				throw new ArgumentException("样本须有限且权重非负", nameof(samples));
			total += item.Weight;
		}
		if (total == 0) return null;
		samples.Sort((a, b) => a.Value.CompareTo(b.Value));
		double target = total * fraction, cumulative = 0;
		double? last = null;
		foreach (var item in samples)
		{
			if (item.Weight == 0) continue;
			last = item.Value;
			cumulative += item.Weight;
			if (fraction < 1 && cumulative >= target) break;
		}
		return last;
	}
}
