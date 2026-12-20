using System;

namespace World.Utils;

/// <summary>严格下三角及同一稀疏结构上的不完全 LDLᵀ 分解。只存一次列索引。</summary>
internal sealed class IncompleteLdlMatrix
{
	readonly int[] _offsets, _columns;
	readonly double[] _factor, _pivots;

	internal IncompleteLdlMatrix(SparseLowerTriangle lower, double[] diagonal)
	{
		_offsets = lower.Offsets;
		_columns = lower.Columns;
		_factor = new double[_columns.Length];
		_pivots = (double[])diagonal.Clone();
		for (int row = 0; row < diagonal.Length; row++)
		{
			int start = _offsets[row];
			for (int entry = start; entry < _offsets[row + 1]; entry++)
			{
				int column = _columns[entry];
				double value = lower.Values[entry];
				int first = start, second = _offsets[column];
				while (first < entry && second < _offsets[column + 1])
				{
					int a = _columns[first], b = _columns[second];
					if (a < b) first++;
					else if (b < a) second++;
					else value -= _factor[first++] * _pivots[a] * _factor[second++];
				}
				_factor[entry] = value / _pivots[column];
				_pivots[row] -= value * value / _pivots[column];
			}
			// 混合符号的外积可能使不完全分解失稳。下限只作用于预条件器。
			_pivots[row] = Math.Max(_pivots[row], .05 * diagonal[row]);
		}
	}

	internal void Precondition(double[] input, double[] output)
	{
		for (int row = 0; row < output.Length; row++)
		{
			double value = input[row];
			for (int k = _offsets[row]; k < _offsets[row + 1]; k++)
				value -= _factor[k] * output[_columns[k]];
			output[row] = value;
		}
		for (int row = 0; row < output.Length; row++) output[row] /= _pivots[row];
		for (int row = output.Length - 1; row >= 0; row--)
		{
			double value = output[row];
			for (int k = _offsets[row]; k < _offsets[row + 1]; k++)
				output[_columns[k]] -= _factor[k] * value;
		}
	}
}
