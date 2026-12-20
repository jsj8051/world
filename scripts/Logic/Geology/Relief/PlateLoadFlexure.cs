using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>同一板块的弹性薄板分担山地、剥蚀和沉积载荷。正载荷下沉，负载荷回弹。</summary>
internal sealed class PlateLoadFlexure(Ball ball, EvolutionSpec spec)
{
	const double BendingLengthKm = 55;
	sealed record PlateSystem(IReadOnlyList<int> Owners, SparseQuadraticSystem Matrix);
	PlateSystem _last;
	readonly double[] _areas = ball.ExactCellAreasKm2.ToArray();
	readonly double _normalKm = spec.InitialContinentalThicknessKm;
	readonly double _densityRatio = spec.ContinentalDensityKgM3 / spec.MantleDensityKgM3;
	readonly double _loadPerKm = spec.IsostaticMetersPerKm(CrustType.Continental)
		* spec.ContinentalDensityKgM3 / spec.MantleDensityKgM3;

	internal float[] Apply(SculptingSurfaceState surface, float[] heights, float[] transient, CancellationToken cancellation)
	{
		if (surface.ContinentalCrust == null) return transient;
		var load = new double[heights.Length];
		bool loaded = false;
		for (int cell = 0; cell < load.Length; cell++)
		{
			var column = surface.ContinentalCrust[cell];
			// 以剥蚀前的山根为参考，避免同一份剥蚀同时减去山地载荷与岩石载荷。
			double originalExcess = surface.CrustTypes[cell] == CrustType.Continental
				? Math.Max(0, column.VolumeKm3 + column.ErodedBedrockKm3 - _normalKm * column.AreaKm2) : 0;
			load[cell] = (_loadPerKm * originalExcess + 1000 * _densityRatio * column.SurfaceLoadKm3) / _areas[cell];
			loaded |= load[cell] != 0;
		}
		if (!loaded) return transient;
		double[] deflection = Solve(surface.PlateOfCell, load, cancellation);
		transient ??= new float[load.Length];
		for (int cell = 0; cell < load.Length; cell++)
		{
			float correction = (float)(load[cell] - deflection[cell]);
			heights[cell] += correction;
			transient[cell] += correction;
		}
		return transient;
	}

	// 线性薄板只需解本轮载荷增量。来源高程已含旧山根、旧沉积物和边界的完整响应。
	internal SculptingSurfaceState ApplySurfaceExchange(SculptingSurfaceState source, ContinentalCrustColumn[] columns,
		CancellationToken cancellation)
	{
		var thicknessM = new double[columns.Length];
		var load = new double[columns.Length];
		bool changed = false;
		for (int cell = 0; cell < columns.Length; cell++)
		{
			double delta = columns[cell].SurfaceLoadKm3 - source.ContinentalCrust[cell].SurfaceLoadKm3;
			thicknessM[cell] = 1000 * delta / _areas[cell];
			load[cell] = _densityRatio * thicknessM[cell];
			changed |= columns[cell] != source.ContinentalCrust[cell];
		}
		if (!changed) return source;
		double[] deflection = Solve(source.PlateOfCell, load, cancellation);
		var heights = new float[columns.Length];
		for (int cell = 0; cell < columns.Length; cell++)
			heights[cell] = (float)(source.HeightM[cell] + thicknessM[cell] - deflection[cell]);
		return source.WithRedistributedRock(heights, columns);
	}

	// 同一轮的山地和河流使用同一板块划分。只缓存几何矩阵，载荷及求解向量每次独立。
	double[] Solve(IReadOnlyList<int> owners, double[] load, CancellationToken cancellation)
	{
		long timing = WorldBuildProfile.Start();
		var system = Volatile.Read(ref _last);
		if (system == null || !ReferenceEquals(owners, system.Owners) && !owners.SequenceEqual(system.Owners))
		{
			system = new PlateSystem(owners, BuildMatrix(owners, cancellation));
			WorldBuildProfile.Mark(ref timing, "flexure matrix");
			Volatile.Write(ref _last, system);
		}
		var rhs = new double[load.Length];
		for (int cell = 0; cell < load.Length; cell++) rhs[cell] = _areas[cell] * load[cell];
		var deflection = new double[load.Length];
		var result = system.Matrix.Solve(rhs, deflection, 1024, 1e-7, cancellation);
		if (timing != 0) WorldBuildProfile.Mark(ref timing, $"flexure solve ({result.Iterations})");
		if (!result.Converged) throw new InvalidOperationException($"板块负载挠曲未收敛，残差 {result.RelativeResidual:G3}。");
		return deflection;
	}

	// Minimize Σ A [(w - local)² + L⁴ (Δw)²]. No bending moment passes between plates.
	SparseQuadraticSystem BuildMatrix(IReadOnlyList<int> owners, CancellationToken cancellation)
	{
		var matrix = new SparseQuadraticBuilder(_areas, expectedWidth: 9);
		// H3 格含中心最多七项。外积随格写入矩阵，无需保留逐格的临时数组。
		Span<int> indices = stackalloc int[7];
		Span<double> weights = stackalloc double[7];
		for (int cell = 0; cell < owners.Count; cell++)
		{
			if ((cell & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			indices[0] = cell;
			weights[0] = 0;
			int index = 1;
			foreach (int other in ball.CellNeighbors[cell])
			{
				if (owners[cell] != owners[other]) continue;
				double distance = ball.CellDirs[cell].DistanceTo(ball.CellDirs[other]) * SphericalFbmNoise.WorldRadiusKm;
				double weight = (_areas[cell] + _areas[other]) / (3 * _areas[cell])
					* (BendingLengthKm * BendingLengthKm / (distance * distance));
				indices[index] = other;
				weights[index++] = weight;
				weights[0] -= weight;
			}
			if (index > 1) matrix.AddOuterProduct(_areas[cell], indices[..index], weights[..index]);
		}
		// 二阶邻接项有混合符号，使用正对角预条件以免不完全分解在细网格上失稳。
		return matrix.Build(SparseQuadraticSystem.Preconditioner.Jacobi);
	}
}
