using System;
using System.Collections.Generic;
using System.Linq;
using World.Utils;

namespace World.Tests;

internal static class SparseQuadraticTests
{
	internal static void WideRowsAndSnapshots()
	{
		const int count = 47;
		var expected = Enumerable.Range(0, count).Select(i => .25 * i - 5).ToArray();
		var rhs = (double[])expected.Clone();
		var builder = new SparseQuadraticBuilder(Enumerable.Repeat(1d, count).ToArray());
		for (int i = 0; i < count - 1; i++)
		{
			int j = (i * 7) % (count - 1);
			builder.AddOuterProduct(.25, [j, count - 1], [1, -1]);
			builder.AddOuterProduct(.75, [count - 1, j], [-1, 1]);
			double delta = expected[j] - expected[^1];
			rhs[j] += delta;
			rhs[^1] -= delta;
		}
		Program.Throws(() => builder.AddOuterProduct(2, [0, 0], [1, 1]), "拒绝同项重复下标，保持之前的组装结果");
		var matrices = Enum.GetValues<SparseQuadraticSystem.Preconditioner>().Select(builder.Build).ToArray();
		builder.AddOuterProduct(4, [0, count - 1], [1, 1]);
		foreach (var matrix in matrices)
		{
			var solution = new double[count];
			Program.True(matrix.Solve(rhs, solution, 64, 1e-12, default).Converged, "宽行矩阵收敛");
			for (int i = 0; i < count; i++)
				Program.Near(solution[i], expected[i], 1e-10, "非连续列、重复累积以及向量尾部");
		}
	}

	internal static void SymmetricRowsPreserveOrder()
	{
		const int count = 65539;
		var random = new Random(118);
		var lower = new Dictionary<int, double>[count];
		var diagonal = new double[count];
		var input = new double[count];
		var expected = new double[count];
		for (int i = 0; i < count; i++)
		{
			lower[i] = new();
			diagonal[i] = 1 + random.NextDouble();
			input[i] = random.NextDouble() - .5;
			expected[i] = diagonal[i] * input[i];
			if (i == 0 || i == count - 1) continue;
			lower[i][i - 1] = random.NextDouble();
			lower[i][i / 2] = -random.NextDouble();
			lower[i][random.Next(i)] = random.NextDouble();
			foreach (int j in lower[i].Keys.Order())
			{
				expected[i] += lower[i][j] * input[j];
				expected[j] += lower[i][j] * input[i];
			}
		}
		var offsets = new int[count + 1];
		var columns = new List<int>();
		var values = new List<double>();
		for (int i = 0; i < count; i++)
		{
			foreach (int j in lower[i].Keys.Order())
			{
				columns.Add(j);
				values.Add(lower[i][j]);
			}
			offsets[i + 1] = values.Count;
		}
		var matrix = new SymmetricRowMatrix(new(offsets, columns.ToArray(), values.ToArray()));
		var actual = new double[count];
		Array.Fill(actual, double.NaN);
		matrix.Multiply(diagonal, input, actual);
		Program.True(actual.AsSpan().SequenceEqual(expected), "并行行边界、孤立行和镜像散加");
	}

	internal static void MixedSigns()
	{
		var diagonal = new[] { 2d, 3, 4, 1, 3 };
		var builder = new SparseQuadraticBuilder(diagonal);
		builder.AddOuterProduct(3, [2, 0, 3], [-1, 2, 3]);
		builder.AddOuterProduct(2, [1, 2, 0], [2, -1, -1]);
		var expected = new[] { 1d, 2, -1, 1, 2 };
		var rhs = new[] { 30d, 22, -30, 55, 6 };
		foreach (var preconditioner in Enum.GetValues<SparseQuadraticSystem.Preconditioner>())
		{
			var matrix = builder.Build(preconditioner);
			var actual = new double[expected.Length];
			var result = matrix.Solve(rhs, actual, 32, 1e-12, default);
			Program.True(result.Converged, "残差收敛");
			for (int i = 0; i < expected.Length; i++)
				Program.Near(actual[i], expected[i], 1e-10, "解析解");
		}
	}
}
