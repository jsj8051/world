using System;

namespace World.Utils;

/// <summary>收集并排序样本。超过上限时按原顺序等步长抽取，下一次收集复用缓冲。</summary>
internal sealed class QuantileSample(int capacity)
{
	readonly float[] _values = new float[capacity];
	int _count;

	internal void Collect(ReadOnlySpan<float> field, int limit)
	{
		field.CopyTo(_values);
		SortSample(field.Length, limit);
	}

	internal void Collect(ReadOnlySpan<float> field, ReadOnlySpan<int> indices, bool positiveOnly = false, int limit = int.MaxValue)
	{
		int count = 0;
		foreach (int i in indices)
			if (!positiveOnly || field[i] > 0f) _values[count++] = field[i];
		SortSample(count, limit);
	}

	void SortSample(int count, int limit)
	{
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
		if (count > limit)
		{
			int stride = 1 + (count - 1) / limit;
			count = 1 + (count - 1) / stride;
			for (int i = 1; i < count; i++) _values[i] = _values[i * stride];
		}
		_count = count;
		Array.Sort(_values, 0, count);
	}

	internal float At(double fraction) => _count == 0 ? 0f
		: _values[Math.Clamp((int)Math.Floor(fraction * _count), 0, _count - 1)];

	internal (float Low, float High) Range(double low, double high) => (At(low), At(high));
}
