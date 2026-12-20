using System;
using System.Collections.Generic;
using Godot;

namespace World.Utils;

/// <summary>用连续球面核连接两层格心。汇总和回分共用面积权重，保持总量与常量密度。</summary>
internal sealed class ConservativeSphericalTransfer
{
	readonly int[] _start, _index;
	readonly double[] _weight, _distributionFraction;
	readonly int _fineCount;
	internal double[] CoarseAreas { get; }

	internal ConservativeSphericalTransfer(Vector3[] fineDirections, double[] fineAreas,
		Vector3[] coarseDirections, int[][] coarseNeighbors, int[] nearestCoarse, double radiusChord)
	{
		_fineCount = fineAreas.Length;
		_start = new int[fineAreas.Length + 1];
		CoarseAreas = new double[coarseDirections.Length];
		var index = new List<int>(8 * fineAreas.Length);
		var weights = new List<double>(8 * fineAreas.Length);
		var neighborhoods = new int[coarseDirections.Length][];
		for (int parent = 0; parent < neighborhoods.Length; parent++)
			neighborhoods[parent] = Neighborhood(parent, coarseNeighbors);

		for (int cell = 0; cell < fineAreas.Length; cell++)
		{
			_start[cell] = index.Count;
			double sum = 0;
			foreach (int parent in neighborhoods[nearestCoarse[cell]])
			{
				double weight = Kernel(fineDirections[cell].DistanceTo(coarseDirections[parent]) / radiusChord);
				if (weight == 0) continue;
				index.Add(parent);
				weights.Add(weight);
				sum += weight;
			}
			if (sum == 0) throw new ArgumentException("球面回分核未覆盖细格");
			for (int entry = _start[cell]; entry < index.Count; entry++)
			{
				weights[entry] /= sum;
				CoarseAreas[index[entry]] += fineAreas[cell] * weights[entry];
			}
		}
		_start[fineAreas.Length] = index.Count;
		_index = index.ToArray();
		_weight = weights.ToArray();
		_distributionFraction = new double[_weight.Length];
		for (int cell = 0; cell < fineAreas.Length; cell++)
		for (int entry = _start[cell]; entry < _start[cell + 1]; entry++)
			_distributionFraction[entry] = fineAreas[cell] * _weight[entry] / CoarseAreas[_index[entry]];
	}

	internal void Aggregate(ReadOnlySpan<double> fine, Span<double> coarse, double divisor = 1)
	{
		if (fine.Length != _fineCount || coarse.Length != CoarseAreas.Length || fine.Overlaps(coarse)
			|| !(divisor > 0) || !double.IsFinite(divisor)) throw new ArgumentException("Invalid transfer buffers or divisor.");
		coarse.Clear();
		for (int cell = 0; cell < fine.Length; cell++)
		{
			double value = fine[cell] / divisor;
			for (int entry = _start[cell]; entry < _start[cell + 1]; entry++) coarse[_index[entry]] += value * _weight[entry];
		}
	}

	internal Vector3[] Average(Vector3[] fine)
	{
		var coarse = new Vector3[CoarseAreas.Length];
		Average(fine, coarse);
		return coarse;
	}

	internal void Average(ReadOnlySpan<Vector3> fine, Span<Vector3> coarse)
	{
		if (fine.Length != _fineCount || coarse.Length != CoarseAreas.Length || fine.Overlaps(coarse))
			throw new ArgumentException("Invalid transfer buffers.");
		coarse.Clear();
		for (int cell = 0; cell < fine.Length; cell++)
		{
			Vector3 value = fine[cell];
			for (int entry = _start[cell]; entry < _start[cell + 1]; entry++)
			{
				ref Vector3 target = ref coarse[_index[entry]];
				float fraction = (float)_distributionFraction[entry];
				target.X += value.X * fraction;
				target.Y += value.Y * fraction;
				target.Z += value.Z * fraction;
			}
		}
	}

	internal void Expand(ReadOnlySpan<double> coarse, Span<double> fine)
	{
		if (coarse.Length != CoarseAreas.Length || fine.Length != _fineCount || coarse.Overlaps(fine))
			throw new ArgumentException("Invalid transfer buffers.");
		for (int cell = 0; cell < fine.Length; cell++)
		{
			double sum = 0;
			for (int entry = _start[cell]; entry < _start[cell + 1]; entry++) sum += coarse[_index[entry]] * _distributionFraction[entry];
			fine[cell] = sum;
		}
	}

	/// <summary>在各粗格的核内按细格偏好重新归一化，保持每个来源的总量。</summary>
	internal void ExpandWeighted(ReadOnlySpan<double> coarse, ReadOnlySpan<float> preference,
		Span<double> fine, Span<double> normalization)
	{
		if (coarse.Length != CoarseAreas.Length || normalization.Length != coarse.Length ||
			fine.Length != _fineCount || preference.Length != _fineCount || coarse.Overlaps(fine) ||
			coarse.Overlaps(normalization) || fine.Overlaps(normalization))
			throw new ArgumentException("Invalid weighted transfer buffers.");
		normalization.Clear();
		for (int cell = 0; cell < _fineCount; cell++)
		{
			float weight = preference[cell];
			if (!(weight > 0) || !float.IsFinite(weight)) throw new ArgumentOutOfRangeException(nameof(preference));
			for (int entry = _start[cell]; entry < _start[cell + 1]; entry++)
				normalization[_index[entry]] += weight * _distributionFraction[entry];
		}
		for (int i = 0; i < coarse.Length; i++)
		{
			if (normalization[i] == 0 && coarse[i] != 0) throw new InvalidOperationException("No covered destination.");
			normalization[i] = normalization[i] > 0 ? coarse[i] / normalization[i] : 0;
		}
		Expand(normalization, fine);
		for (int cell = 0; cell < _fineCount; cell++) fine[cell] *= preference[cell];
	}

	internal static double Kernel(double distance)
	{
		double remaining = Math.Max(0, 1 - distance);
		return remaining * remaining * remaining * remaining * (1 + 4 * distance);
	}

	internal static int[] Neighborhood(int cell, int[][] neighbors)
	{
		var result = new List<int>(19) { cell };
		foreach (int neighbor in neighbors[cell]) result.Add(neighbor);
		int firstRingEnd = result.Count;
		for (int i = 1; i < firstRingEnd; i++)
		foreach (int neighbor in neighbors[result[i]])
			if (!result.Contains(neighbor)) result.Add(neighbor);
		return result.ToArray();
	}
}
