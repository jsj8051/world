using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace World.Utils;

/// <summary>按连续行分块的对称矩阵。块内只读一次下三角，跨块项由目标块延后补齐镜像。</summary>
internal sealed class SymmetricRowMatrix
{
	readonly record struct Mirror(int Source, int Entry);
	readonly int[] _offsets, _columns;
	readonly double[] _values;
	readonly Mirror[][] _mirrors;
	readonly int _blockSize;

	internal SymmetricRowMatrix(SparseLowerTriangle lower)
	{
		_offsets = lower.Offsets;
		_columns = lower.Columns;
		_values = lower.Values;
		int count = _offsets.Length - 1;
		int blocks = Math.Clamp(count / 16384, 1, Math.Min(32, 2 * Environment.ProcessorCount));
		_blockSize = Math.Max(1, (count + blocks - 1) / blocks);
		var mirrors = new List<Mirror>[blocks];
		for (int i = 0; i < blocks; i++) mirrors[i] = new();
		for (int i = _blockSize; i < count; i++)
		{
			int first = i / _blockSize * _blockSize;
			for (int k = _offsets[i]; k < _offsets[i + 1] && _columns[k] < first; k++)
				mirrors[_columns[k] / _blockSize].Add(new(i, k));
		}
		_mirrors = Array.ConvertAll(mirrors, entries => entries.ToArray());
	}

	internal void Multiply(double[] diagonal, double[] input, double[] output)
	{
		if (_mirrors.Length == 1) MultiplyBlock(0, diagonal, input, output);
		else Parallel.For(0, _mirrors.Length, block => MultiplyBlock(block, diagonal, input, output));
	}

	void MultiplyBlock(int block, double[] diagonal, double[] input, double[] output)
	{
		int start = block * _blockSize;
		int end = Math.Min(start + _blockSize, output.Length);
		for (int row = start; row < end; row++)
		{
			double x = input[row], sum = diagonal[row] * x;
			int limit = _offsets[row + 1];
			for (int k = _offsets[row]; k < limit; k++)
			{
				int column = _columns[k];
				double value = _values[k];
				sum += value * input[column];
				if (column >= start) output[column] += value * x;
			}
			output[row] = sum;
		}
		// 每块只写自己的输出区间。外块源行号均更大，按构造顺序追加可保持逐项累加顺序。
		foreach (var mirror in _mirrors[block])
		{
			int k = mirror.Entry;
			output[_columns[k]] += _values[k] * input[mirror.Source];
		}
	}
}
