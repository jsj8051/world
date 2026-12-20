using System;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using H3 = World.Utils.H3.H3;
using World.Utils;

namespace World.Logic;

/// <summary>Steady circulation for all three wind closures on one shared mesh. 通量尺度只做稳态耦合，不是时间步长。</summary>
internal sealed class ConservativeWindSolver
{
	internal const float ThermalGainMultiplier = 1.5f;
	const double AirDensity = 1.2;
	const double FluxRelaxationScaleSeconds = 0.5 * 86400;
	const double ReferenceWaveSpeedMs = 40;
	const double FluxScale = FluxRelaxationScaleSeconds * ReferenceWaveSpeedMs * ReferenceWaveSpeedMs;
	const int RedistributionPasses = 3;

	readonly CirculationOperator _fine;
	readonly CirculationOperator _coarse;
	readonly ConservativeFaceTransport _transport;
	readonly int[] _parent;
	readonly double[] _parentArea;
	readonly CirculationInterpolation.InterpolationWeight[][] _interpolation;
	readonly CirculationOperator.PressureStencil _lowPressure;
	readonly ClimateGrid _grid;
	readonly Vector3[] _east;
	readonly Vector3[] _north;
	readonly float[] _coriolis;
	readonly float[] _lowAngle;
	readonly float[] _freeAngle;
	readonly float[] _surfaceAngleOcean;
	readonly float[] _surfaceAngleLand;
	readonly float[] _freeSpeedScale;
	readonly float[] _surfaceSpeedOcean;
	readonly float[] _surfaceSpeedLand;
	readonly float[] _terrainMobility;
	readonly float _referenceSpeed;
	readonly float _lowFriction;
	readonly float _freeFriction;

	internal ClimateGrid Grid => _fine.Grid;

	/// <summary>按粗层父格聚合海陆与海拔，供粗层风诊断使用（H3 等积，按格数平均即可）。</summary>
	internal static ClimateGrid BuildCoarseGrid(ClimateGrid fine, CoarseLayer coarse)
	{
		if (fine == null) throw new ArgumentNullException(nameof(fine));
		if (coarse == null) throw new ArgumentNullException(nameof(coarse));
		var counts = new int[coarse.Count];
		var landCounts = new int[coarse.Count];
		var heights = new double[coarse.Count];
		for (int i = 0; i < fine.Count; i++)
		{
			int cell = coarse.CoarseOfCell[i];
			counts[cell]++;
			if (fine.Land[i]) landCounts[cell]++;
			heights[cell] += Math.Max(fine.HeightM[i], 0);
		}
		var land = new bool[coarse.Count];
		var height = new float[coarse.Count];
		for (int cell = 0; cell < coarse.Count; cell++)
		{
			land[cell] = counts[cell] > 0 && landCounts[cell] * 2 >= counts[cell];
			height[cell] = counts[cell] > 0 ? (float)(heights[cell] / counts[cell]) : 0f;
		}
		return ClimateGrid.FromArrays(coarse.Dirs, coarse.Neighbors, land, height,
			fine.RadiusKm, coarse.NeighborKm);
	}

	public ConservativeWindSolver(Ball ball, ClimateGrid grid, ClimateSpec spec, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		if (!(spec.FrictionSurface > 0) || !(spec.FrictionLandFactor > 0) || !(spec.WindSpeedRefMs > 0) ||
			!(spec.FrictionFreeFactor > 0 && spec.FrictionFreeFactor <= spec.FrictionLowFactor && spec.FrictionLowFactor <= 1))
			throw new ArgumentOutOfRangeException(nameof(spec), "风的摩擦参数和参考风速必须为正，且自由风摩擦不大于低空风。");
		_referenceSpeed = spec.WindSpeedRefMs;
		_lowFriction = spec.FrictionLowFactor;
		_freeFriction = spec.FrictionFreeFactor;
		_grid = grid;
		int n = grid.Count;
		_east = new Vector3[n];
		_north = new Vector3[n];
		_coriolis = new float[n];
		_lowAngle = new float[n];
		_freeAngle = new float[n];
		_surfaceAngleOcean = new float[n];
		_surfaceAngleLand = new float[n];
		_freeSpeedScale = new float[n];
		_surfaceSpeedOcean = new float[n];
		_surfaceSpeedLand = new float[n];
		_terrainMobility = new float[n];
		double rSea = spec.FrictionSurface;
		double rLow = rSea * _lowFriction;
		double rFree = rSea * _freeFriction;
		double rLand = rSea * spec.FrictionLandFactor;
		double sign = spec.Prograde ? 1 : -1;
		for (int i = 0; i < n; i++)
		{
			_north[i] = TangentField.NorthTangent(grid.Dirs[i]);
			_east[i] = TangentField.EastTangent(grid.Dirs[i], _north[i]);
			float f = (float)(2 * 7.2921e-5 * spec.RotationSpeed * sign * Math.Sin(grid.LatRad(i)));
			_coriolis[i] = f;
			_lowAngle[i] = MathF.Atan2(f, (float)rLow);
			_freeAngle[i] = MathF.Atan2(f, (float)rFree);
			_surfaceAngleOcean[i] = MathF.Atan2(f, (float)rSea);
			_surfaceAngleLand[i] = MathF.Atan2(f, (float)rLand);
			float lowNormSquared = (float)(rLow * rLow + f * f);
			_freeSpeedScale[i] = MathF.Sqrt(lowNormSquared / (float)(rFree * rFree + f * f));
			_surfaceSpeedOcean[i] = MathF.Sqrt(lowNormSquared / (float)(rSea * rSea + f * f));
			_surfaceSpeedLand[i] = MathF.Sqrt(lowNormSquared / (float)(rLand * rLand + f * f));
			float t = Math.Clamp(grid.HeightM[i] / 2500f, 0f, 1f);
			_terrainMobility[i] = 1 - 0.45f * t * t * (3 - 2 * t);
		}
		long setup = WorldBuildProfile.Start();
		_fine = new CirculationOperator(ball, grid, spec, cancellation);
		WorldBuildProfile.Mark(ref setup, "wind-setup fine operator");

		// Keep the local flux correction bounded to at most two H3 levels.
		var coarseBall = ball == null || ball.Res <= 2 ? ball : new Ball(Math.Max(2, ball.Res - 2), 1f);
		if (ReferenceEquals(coarseBall, ball))
		{
			_coarse = _fine;
			_transport = new ConservativeFaceTransport(ball, grid, _fine, _fine, Enumerable.Range(0, grid.Count).ToArray(),
				prepareCurl: false, cancellation);
		}
		else
		{
			_parent = new int[grid.Count];
			_parentArea = new double[coarseBall.CellIds.Length];
			var landArea = new double[_parentArea.Length];
			var height = new double[_parentArea.Length];
			for (int i = 0; i < grid.Count; i++)
			{
				if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
				int parent = coarseBall.CellIndexOf(H3.CellToParent(ball.CellIds[i], coarseBall.Res));
				_parent[i] = parent;
				double area = _fine.CellAreas[i];
				_parentArea[parent] += area;
				if (grid.Land[i]) landArea[parent] += area;
				height[parent] += area * Math.Max(grid.HeightM[i], 0);
			}
			var coarseLand = landArea.Select((area, i) => area >= 0.5 * _parentArea[i]).ToArray();
			var coarseGrid = ClimateGrid.FromArrays(coarseBall.CellDirs, coarseBall.CellNeighbors, coarseLand,
				height.Select((value, i) => (float)(value / _parentArea[i])).ToArray(),
				grid.RadiusKm, SpatialScale.Of(coarseBall).NeighborCenterKm);
			_coarse = new CirculationOperator(coarseBall, coarseGrid, spec, cancellation);
			WorldBuildProfile.Mark(ref setup, "wind-setup coarse operator");
			_interpolation = CirculationInterpolation.BuildInterpolation(grid, coarseGrid, _parent, cancellation);
			WorldBuildProfile.Mark(ref setup, "wind-setup interpolation");
			_transport = new ConservativeFaceTransport(ball, grid, _fine, _coarse, _parent, prepareCurl: false, cancellation);
			WorldBuildProfile.Mark(ref setup, "wind-setup transport factors");
			if (_transport.UnmatchedCrossingCount != 0)
				throw new InvalidOperationException("守恒风网格包含没有对应粗格边的细格边。");
			_lowPressure = BuildPressureStencil(_lowFriction, false, cancellation);
			WorldBuildProfile.Mark(ref setup, "wind-setup pressure stencils");
		}
	}

	CirculationOperator.PressureStencil BuildPressureStencil(double friction, bool terrain, CancellationToken cancellation)
	{
		_coarse.ConfigureMobility(friction, terrain);
		_coarse.SetRelaxation(FluxScale);
		return _coarse.BuildPressureStencil(cancellation);
	}

	/// <summary>
	/// 只解低空闭合（水汽输送层），地面与自由低层风由摩擦/科氏角的局部响应推导。
	/// 这是雕刻世界的诊断近似：保留三档风的顺序与偏转趋势，不为展示层重复解两次椭圆方程。
	/// </summary>
	public (Vector3[] Surface, Vector3[] Low, Vector3[] Free) SolveMonth(float[] targetPressureHpa,
		int[] upstream, float[] speed, CancellationToken cancellation)
	{
		var target = ToPotential(_fine, targetPressureHpa);
		var coarseTarget = _parent == null ? target : Aggregate(target);
		var low = Solve(target, coarseTarget, _lowFriction, false, _lowPressure, upstream, speed, cancellation);
		return (DeriveSurface(low), low, DeriveFree(low));
	}

	Vector3[] DeriveSurface(Vector3[] low)
	{
		var result = new Vector3[low.Length];
		for (int i = 0; i < result.Length; i++)
		{
			bool land = _grid.Land[i];
			float angle = (land ? _surfaceAngleLand[i] : _surfaceAngleOcean[i]) - _lowAngle[i];
			float scale = (land ? _surfaceSpeedLand[i] : _surfaceSpeedOcean[i])
				* (land ? _terrainMobility[i] : 1f);
			result[i] = RotateAndScale(low[i], i, angle, scale);
		}
		return result;
	}

	Vector3[] DeriveFree(Vector3[] low)
	{
		var result = new Vector3[low.Length];
		for (int i = 0; i < result.Length; i++)
			result[i] = RotateAndScale(low[i], i, _freeAngle[i] - _lowAngle[i], _freeSpeedScale[i]);
		return result;
	}

	Vector3 RotateAndScale(Vector3 wind, int cell, float delta, float scale)
	{
		float sign = _coriolis[cell] >= 0 ? 1f : -1f;
		float cos = MathF.Cos(delta), sin = MathF.Sin(delta) * sign;
		float east = wind.Dot(_east[cell]), north = wind.Dot(_north[cell]);
		var result = _east[cell] * (east * cos - north * sin)
			+ _north[cell] * (east * sin + north * cos);
		result *= scale;
		float length = result.Length();
		return length > 1f ? result / length : result;
	}

	Vector3[] Solve(double[] target, double[] coarseTarget, double friction, bool terrain,
		CirculationOperator.PressureStencil stencil, int[] upstream, float[] speed, CancellationToken cancellation)
	{
		long timing = WorldBuildProfile.Start();
		cancellation.ThrowIfCancellationRequested();
		_fine.ConfigureMobility(friction, terrain);
		if (_parent != null) _coarse.ConfigureMobility(friction, terrain);
		WorldBuildProfile.Mark(ref timing, "wind-detail mobility");
		_coarse.SetRelaxation(FluxScale);
		var solution = new double[coarseTarget.Length];
		_coarse.Solve(coarseTarget, solution, cancellation: cancellation, stencil: stencil);
		double residual = _coarse.RelativeResidual(solution, coarseTarget);
		// Restart from the best finite iterate when the recursive residual loses accuracy.
		for (int retry = 0; retry < 3 && double.IsFinite(residual) && residual > CirculationOperator.ResidualTolerance; retry++)
		{
			_coarse.Solve(coarseTarget, solution, initial: solution, cancellation: cancellation);
			residual = _coarse.RelativeResidual(solution, coarseTarget);
		}
		if (!double.IsFinite(residual) || residual > CirculationOperator.ResidualTolerance)
			throw new InvalidOperationException($"守恒风求解未收敛（相对残差 {residual:E2}）。");

		var coarseFlux = new double[_coarse.Edges.Length];
		_coarse.BuildFaceFlux(solution, coarseFlux);
		WorldBuildProfile.Mark(ref timing, "wind-detail coarse solve");
		if (_parent == null) return _transport.BuildWind(coarseFlux, _referenceSpeed, upstream, speed);

		// Interpolate the coarse solution's departure from its target, shared by all children.
		for (int i = 0; i < solution.Length; i++) solution[i] -= coarseTarget[i];
		var reconstructed = new double[target.Length];
		var desired = new double[target.Length];
		for (int i = 0; i < target.Length; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			double adjustment = 0;
			foreach (var weight in _interpolation[i])
				adjustment += weight.Weight * solution[weight.Cell];
			reconstructed[i] = target[i] + adjustment;
			desired[i] = -adjustment * _fine.CellAreas[i] / FluxScale;
		}
		var flux = new double[_fine.Edges.Length];
		_fine.BuildFaceFlux(reconstructed, flux);
		WorldBuildProfile.Mark(ref timing, "wind-detail fine reconstruction");
		var budget = _transport.Correct(coarseFlux, flux, desired, RedistributionPasses, cancellation);
		WorldBuildProfile.Mark(ref timing, "wind-detail flux correction");
		if (!(Math.Max(budget.Fine, Math.Max(budget.Parent, budget.Crossing)) < 1e-9))
			throw new InvalidOperationException("守恒风的粗细网格通量收支未闭合。");
		var wind = _transport.BuildWind(flux, _referenceSpeed, upstream, speed);
		WorldBuildProfile.Mark(ref timing, "wind-detail vector reconstruction");
		return wind;
	}

	internal static double[] ToPotential(CirculationOperator model, float[] pressureHpa)
	{
		var potential = new double[pressureHpa.Length];
		for (int i = 0; i < potential.Length; i++) potential[i] = pressureHpa[i] * 100.0 / AirDensity;
		double mean = model.AreaMean(potential);
		for (int i = 0; i < potential.Length; i++) potential[i] -= mean;
		return potential;
	}

	double[] Aggregate(double[] target)
	{
		var coarse = new double[_parentArea.Length];
		for (int i = 0; i < target.Length; i++) coarse[_parent[i]] += target[i] * _fine.CellAreas[i];
		for (int i = 0; i < coarse.Length; i++) coarse[i] /= _parentArea[i];
		return coarse;
	}
}
