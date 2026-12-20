using System;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>在连续形变期搬运来源坐标，避免每次亚格移动都重建丘陵、陆架和海盆的高程。</summary>
internal sealed class BasementAdvection
{
	readonly Ball _ball;
	readonly SculptingSurfaceState _previous;
	readonly BasementReference _prior;
	readonly SculptingElevationSampler _sampler;
	readonly PlateElevationState _anchor;
	readonly Vector3[] _origins;
	readonly double _spacing;

	internal BasementAdvection(Ball ball, WorldSculptingState source, long round, CancellationToken cancellation)
	{
		_ball = ball;
		_previous = source.Surface;
		_spacing = SpatialScale.Of(ball).NeighborCenterKm / SphericalFbmNoise.WorldRadiusKm;
		var prior = source.ModuleStates.Find<BasementReference>();
		// 限制回溯距离，防止长期拉伸导致参考网格过度畸变。
		if (prior != null && prior.Round == round - 1 && prior.MaximumTravel < 4 * _spacing)
			_prior = prior;
		_anchor = _prior?.Elevations ?? PlateElevationState.FromSurface(_previous, cancellation);
		_sampler = new SculptingElevationSampler(ball, _anchor);
		_origins = new Vector3[_previous.CellCount];
	}

	internal bool TrySample(int cell, int plate, CrustType crust, Vector3 point, out float height)
	{
		height = 0;
		if (plate >= _anchor.PlateCount) return false;
		int nearest = BallGeoIndex.CellAt(_ball, point);
		var delta = Vector3.Zero;
		float sum = 0;
		if (_prior != null)
		{
			if (!Valid(nearest)) return false;
			// 插值位移而非绝对坐标。同板近似平移时，格内的分数位移不会丢失。
			Add(nearest);
			foreach (int neighbor in _ball.CellNeighbors[nearest])
				if (Valid(neighbor)) Add(neighbor);
			point = (point + delta / sum).Normalized();
		}
		if (!_sampler.TrySample(plate, crust, point, _prior == null ? nearest : -1, out height)) return false;
		_origins[cell] = point;
		return true;

		bool Valid(int i) => _prior.Origins[i] != Vector3.Zero && _prior.Owners[i] == plate
			&& _previous.PlateOfCell[i] == plate && _previous.CrustTypes[i] == crust
			&& Math.Abs(_prior.Heights[i] - _previous.BaseHeightM[i]) < .001f;

		void Add(int i)
		{
			var center = _ball.CellDirs[i];
			float weight = 1 / Math.Max(1e-12f, center.DistanceSquaredTo(point));
			delta += (_prior.Origins[i] - center) * weight;
			sum += weight;
		}
	}

	internal BasementReference Finish(long round, SculptingSurfaceGaps.Columns columns, bool[] missing)
	{
		double max = 0;
		for (int i = 0; i < _origins.Length; i++)
		{
			if (missing[i]) _origins[i] = Vector3.Zero;
			if (_origins[i] != Vector3.Zero) max = Math.Max(max, _origins[i].DistanceSquaredTo(_ball.CellDirs[i]));
		}
		return new(round, _anchor, _origins, columns.Owners, columns.Heights, Math.Sqrt(max));
	}
}
