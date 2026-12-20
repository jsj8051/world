using System;
using System.Numerics;
using System.Threading;

namespace World.Utils;

/// <summary>Positive diagonal plus sparse weighted outer products, solved by preconditioned conjugate gradients.</summary>
internal sealed class SparseQuadraticSystem
{
	internal enum Preconditioner { IncompleteLDL, Jacobi }
	internal readonly record struct SolveResult(bool Converged, int Iterations, double RelativeResidual);
	readonly double[] _diagonal;
	readonly IncompleteLdlMatrix _ldl;
	readonly SymmetricRowMatrix _symmetricRows;

	internal SparseQuadraticSystem(double[] diagonal, SparseLowerTriangle lower, Preconditioner preconditioner)
	{
		_diagonal = diagonal;
		_symmetricRows = new SymmetricRowMatrix(lower);
		if (preconditioner == Preconditioner.IncompleteLDL) _ldl = new IncompleteLdlMatrix(lower, diagonal);
	}

	internal SolveResult Solve(double[] rhs, double[] solution, int maximumIterations,
		double relativeTolerance, CancellationToken cancellation)
	{
		if (rhs.Length != _diagonal.Length || solution.Length != rhs.Length || maximumIterations < 1
			|| !(relativeTolerance > 0 && relativeTolerance < 1)) throw new ArgumentException("Invalid solve arguments.");
		cancellation.ThrowIfCancellationRequested();
		Array.Clear(solution);
		double norm = Dot(rhs, rhs);
		if (norm <= 1e-30) return new(true, 0, 0);
		var residual = (double[])rhs.Clone();
		var product = new double[rhs.Length];
		var direction = new double[rhs.Length];
		double rho = PreconditionAndDot(residual, direction);
		double relative = 1;
		for (int iteration = 1; iteration <= maximumIterations; iteration++)
		{
			cancellation.ThrowIfCancellationRequested();
			_symmetricRows.Multiply(_diagonal, direction, product);
			double denominator = Dot(direction, product);
			if (!(denominator > 0) || !double.IsFinite(denominator)) return new(false, iteration, relative);
			double alpha = rho / denominator;
			// 消费完 A·p 后复用其缓冲区存储预条件残差。Jacobi 可逐元完成。
			double squared = UpdateResidual(alpha, solution, direction, residual, product, out double next);
			relative = Math.Sqrt(squared / norm);
			bool restart = relative <= relativeTolerance;
			if (restart)
			{
				_symmetricRows.Multiply(_diagonal, solution, product);
				for (int i = 0; i < rhs.Length; i++) residual[i] = rhs[i] - product[i];
				relative = Math.Sqrt(Dot(residual, residual) / norm);
				if (relative <= relativeTolerance) return new(true, iteration, relative);
			}
			if (restart || _ldl != null) next = PreconditionAndDot(residual, product);
			UpdateDirection(direction, product, restart ? 0 : next / rho);
			rho = next;
		}
		return new(false, maximumIterations, relative);
	}

	double UpdateResidual(double alpha, double[] solution, double[] direction, double[] residual,
		double[] product, out double next)
	{
		double squared = 0;
		next = 0;
		for (int i = 0; i < solution.Length; i++)
		{
			solution[i] += alpha * direction[i];
			double r = residual[i] -= alpha * product[i];
			squared += r * r;
			if (_ldl != null) continue;
			product[i] = r / _diagonal[i];
			next += r * product[i];
		}
		return squared;
	}

	static void UpdateDirection(double[] direction, double[] preconditioned, double beta)
	{
		// 只并行各元素的独立运算，所有内积仍按原索引顺序累加。
		int i = 0;
		if (Vector.IsHardwareAccelerated)
		{
			var scale = new Vector<double>(beta);
			for (; i <= direction.Length - Vector<double>.Count; i += Vector<double>.Count)
			{
				var previous = new Vector<double>(direction, i);
				var value = new Vector<double>(preconditioned, i) + scale * previous;
				value.CopyTo(direction, i);
			}
		}
		for (; i < direction.Length; i++) direction[i] = preconditioned[i] + beta * direction[i];
	}

	double PreconditionAndDot(double[] input, double[] output)
	{
		if (_ldl != null)
		{
			_ldl.Precondition(input, output);
			return Dot(input, output);
		}
		double sum = 0;
		for (int i = 0; i < input.Length; i++)
		{
			output[i] = input[i] / _diagonal[i];
			sum += input[i] * output[i];
		}
		return sum;
	}

	static double Dot(double[] a, double[] b) { double value = 0; for (int i = 0; i < a.Length; i++) value += a[i] * b[i]; return value; }
}
