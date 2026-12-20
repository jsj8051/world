using System;
using System.Collections.Generic;
using System.Threading;

namespace World.Utils;

/// <summary>Positive diagonal plus weighted graph Laplacian; conjugate gradients with a zero-fill incomplete LDLᵀ factor.</summary>
internal sealed class SparseSpringSystem
{
	internal readonly record struct Edge(int First, int Second, double Weight);
	internal readonly record struct SolveResult(bool Converged, int Iterations, double RelativeResidual);
	readonly Edge[] _edges;
	readonly double[] _mass, _diagonal, _residual, _direction, _product, _preconditioned;
	readonly int[][] _lowerColumns;
	readonly double[][] _lowerValues;
	readonly double[] _factorDiagonal;

	internal SparseSpringSystem(double[] mass, Edge[] edges)
	{
		_mass = (double[])mass.Clone();
		_edges = edges;
		_diagonal = (double[])mass.Clone();
		foreach (double value in mass)
			if (!(value > 0) || !double.IsFinite(value)) throw new ArgumentException("Diagonal must be positive and finite.", nameof(mass));
		foreach (var edge in edges)
		{
			if ((uint)edge.First >= mass.Length || (uint)edge.Second >= mass.Length || edge.First == edge.Second
				|| !(edge.Weight > 0) || !double.IsFinite(edge.Weight)) throw new ArgumentException("Invalid spring.", nameof(edges));
			_diagonal[edge.First] += edge.Weight;
			_diagonal[edge.Second] += edge.Weight;
		}
		_residual = new double[mass.Length];
		_direction = new double[mass.Length];
		_product = new double[mass.Length];
		_preconditioned = new double[mass.Length];
		(_lowerColumns, _lowerValues, _factorDiagonal) = FactorPreconditioner();
	}

	internal SolveResult Solve(ReadOnlySpan<double> rhs, Span<double> solution, int maximumIterations,
		double relativeTolerance, CancellationToken cancellation)
	{
		if (rhs.Length != _mass.Length || solution.Length != rhs.Length || maximumIterations < 1
			|| !(relativeTolerance > 0 && relativeTolerance < 1)) throw new ArgumentException("Invalid solve arguments.");
		cancellation.ThrowIfCancellationRequested();
		solution.Clear();
		double norm = Dot(rhs, rhs);
		if (norm <= 1e-30) return new(true, 0, 0);
		rhs.CopyTo(_residual);
		Precondition(_residual, _preconditioned);
		_preconditioned.CopyTo(_direction, 0);
		double previous = Dot(_residual, _preconditioned);
		double relative = 1;
		for (int iteration = 1; iteration <= maximumIterations; iteration++)
		{
			cancellation.ThrowIfCancellationRequested();
			Multiply(_direction, _product);
			double denominator = Dot(_direction, _product);
			if (!(denominator > 0) || !double.IsFinite(denominator)) return new(false, iteration, relative);
			double alpha = previous / denominator;
			for (int i = 0; i < rhs.Length; i++)
			{
				solution[i] += alpha * _direction[i];
				_residual[i] -= alpha * _product[i];
			}
			relative = Math.Sqrt(Dot(_residual, _residual) / norm);
			bool restart = false;
			if (relative <= relativeTolerance)
			{
				// Check the actual residual before publishing a converged solution.
				Multiply(solution, _product);
				for (int i = 0; i < rhs.Length; i++) _residual[i] = rhs[i] - _product[i];
				relative = Math.Sqrt(Dot(_residual, _residual) / norm);
				if (relative <= relativeTolerance) return new(true, iteration, relative);
				restart = true;
			}
			Precondition(_residual, _preconditioned);
			double next = Dot(_residual, _preconditioned);
			double beta = restart ? 0 : next / previous;
			for (int i = 0; i < rhs.Length; i++) _direction[i] = _preconditioned[i] + beta * _direction[i];
			previous = next;
		}
		return new(false, maximumIterations, relative);
	}

	(int[][] Columns, double[][] Values, double[] Diagonal) FactorPreconditioner()
	{
		int count = _mass.Length;
		var rows = new Dictionary<int, double>[count];
		for (int i = 0; i < count; i++) rows[i] = new();
		foreach (var edge in _edges)
		{
			int high = Math.Max(edge.First, edge.Second), low = Math.Min(edge.First, edge.Second);
			rows[high][low] = rows[high].GetValueOrDefault(low) - edge.Weight;
		}
		var columns = new int[count][];
		var values = new double[count][];
		var diagonal = (double[])_diagonal.Clone();
		for (int row = 0; row < count; row++)
		{
			columns[row] = new int[rows[row].Count]; rows[row].Keys.CopyTo(columns[row], 0);
			Array.Sort(columns[row]); values[row] = new double[columns[row].Length];
			for (int entry = 0; entry < columns[row].Length; entry++)
			{
				int column = columns[row][entry];
				double value = rows[row][column];
				int first = 0, second = 0;
				while (first < entry && second < columns[column].Length)
				{
					int a = columns[row][first], b = columns[column][second];
					if (a < b) first++;
					else if (b < a) second++;
					else { value -= values[row][first++] * diagonal[a] * values[column][second++]; }
				}
				value /= diagonal[column]; values[row][entry] = value;
				diagonal[row] -= value * value * diagonal[column];
			}
			if (!(diagonal[row] > 0) || !double.IsFinite(diagonal[row]))
				throw new ArgumentException("Spring system has an invalid incomplete factor.");
		}
		return (columns, values, diagonal);
	}

	void Precondition(ReadOnlySpan<double> input, Span<double> output)
	{
		input.CopyTo(output);
		for (int row = 0; row < output.Length; row++)
			for (int entry = 0; entry < _lowerColumns[row].Length; entry++)
				output[row] -= _lowerValues[row][entry] * output[_lowerColumns[row][entry]];
		for (int row = 0; row < output.Length; row++) output[row] /= _factorDiagonal[row];
		for (int row = output.Length - 1; row >= 0; row--)
			for (int entry = 0; entry < _lowerColumns[row].Length; entry++)
				output[_lowerColumns[row][entry]] -= _lowerValues[row][entry] * output[row];
	}

	void Multiply(ReadOnlySpan<double> input, Span<double> output)
	{
		for (int i = 0; i < input.Length; i++) output[i] = _mass[i] * input[i];
		foreach (var edge in _edges)
		{
			double flux = edge.Weight * (input[edge.First] - input[edge.Second]);
			output[edge.First] += flux;
			output[edge.Second] -= flux;
		}
	}

	static double Dot(ReadOnlySpan<double> first, ReadOnlySpan<double> second)
	{
		double value = 0;
		for (int i = 0; i < first.Length; i++) value += first[i] * second[i];
		return value;
	}
}
