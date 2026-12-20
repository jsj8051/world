using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace World.Utils;

/// <summary>按输入顺序累积正权外积，构建独立的对称线性系统。仅保存严格下三角和对角线。</summary>
internal sealed class SparseQuadraticBuilder
{
	readonly double[] _diagonal;
	readonly Dictionary<int, double>[] _rows;
	readonly int _expectedWidth;

	internal SparseQuadraticBuilder(ReadOnlySpan<double> diagonal, int expectedWidth = 4)
	{
		foreach (double value in diagonal)
			if (!(value > 0) || !double.IsFinite(value)) throw new ArgumentException("Invalid positive diagonal.");
		_diagonal = diagonal.ToArray();
		_rows = new Dictionary<int, double>[diagonal.Length];
		_expectedWidth = expectedWidth;
	}

	internal void AddOuterProduct(double weight, ReadOnlySpan<int> indices, ReadOnlySpan<double> coefficients)
	{
		if (!(weight > 0) || !double.IsFinite(weight) || indices.Length != coefficients.Length)
			throw new ArgumentException("Invalid quadratic term.");
		for (int i = 0; i < indices.Length; i++)
		{
			if ((uint)indices[i] >= _rows.Length || !double.IsFinite(coefficients[i]))
				throw new ArgumentException("Invalid quadratic coefficient.");
			if (indices[..i].Contains(indices[i])) throw new ArgumentException("Quadratic indices must be distinct.");
		}
		for (int i = 0; i < indices.Length; i++)
		{
			int a = indices[i];
			double weighted = weight * coefficients[i];
			_diagonal[a] += weighted * coefficients[i];
			for (int j = 0; j < i; j++)
			{
				int b = indices[j];
				var row = _rows[Math.Max(a, b)] ??= new(_expectedWidth);
				CollectionsMarshal.GetValueRefOrAddDefault(row, Math.Min(a, b), out _) += weighted * coefficients[j];
			}
		}
	}

	internal SparseQuadraticSystem Build(SparseQuadraticSystem.Preconditioner preconditioner)
	{
		var offsets = new int[_rows.Length + 1];
		for (int i = 0; i < _rows.Length; i++) offsets[i + 1] = checked(offsets[i] + (_rows[i]?.Count ?? 0));
		var columns = new int[offsets[^1]];
		var values = new double[columns.Length];
		for (int i = 0; i < _rows.Length; i++)
		{
			if (_rows[i] == null) continue;
			int cursor = offsets[i];
			foreach (var (column, value) in _rows[i])
			{
				columns[cursor] = column;
				values[cursor++] = value;
			}
			Array.Sort(columns, values, offsets[i], _rows[i].Count);
		}
		return new SparseQuadraticSystem((double[])_diagonal.Clone(), new(offsets, columns, values), preconditioner);
	}

}

/// <summary>压缩行格式的严格下三角，每行按列号递增。</summary>
internal sealed record SparseLowerTriangle(int[] Offsets, int[] Columns, double[] Values);
