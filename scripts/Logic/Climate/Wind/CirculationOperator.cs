using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;
using H3 = World.Utils.H3.H3;

namespace World.Logic;

internal sealed class CirculationOperator
{
	internal const double ResidualTolerance = 1e-7;

	readonly record struct Neighbor(int Cell, Vector3 GradientWeight);
	public readonly record struct Edge(int Left, int Right, int FirstVertex, int SecondVertex, double LengthM, Vector3 Normal);
	readonly record struct EdgeDynamics(double DistanceM, double Coriolis, double Drag, double TerrainMobility,
		float LeftEast, float LeftNorth, float RightEast, float RightNorth);
	readonly ClimateGrid _grid;
	readonly double[] _area;
	readonly double _totalArea;
	readonly Neighbor[][] _neighbors;
	readonly Edge[] _edges;
	readonly EdgeDynamics[] _dynamics;
	readonly Vector3[] _east;
	readonly Vector3[] _north;
	readonly ThreadLocal<(double East, double North)[]> _gradient;
	readonly ThreadLocal<double[]> _inverseDiagonal;
	readonly ThreadLocal<double[][]> _work;
	readonly ThreadLocal<(double Normal, double Rotation)[]> _mobility;
	readonly ThreadLocal<double[]> _directFactor;
	readonly ThreadLocal<int[]> _directPivots;
	readonly bool _synthetic;
	double _fluxScale;

	public double[] CellAreas => _area;
	public ClimateGrid Grid => _grid;
	public double FluxScale => _fluxScale;
	public Edge[] Edges => _edges;

	public void BuildFaceFlux(double[] potential, double[] flux)
	{
		BuildGradient(potential);
		for (int i = 0; i < _edges.Length; i++)
			flux[i] = _edges[i].LengthM * NormalVelocity(i, potential);
	}

	public CirculationOperator(Ball ball, ClimateGrid grid, ClimateSpec spec, CancellationToken cancellation = default)
	{
		_grid = grid;
		_synthetic = ball == null;
		_area = new double[grid.Count];
		double radiusM = grid.RadiusKm * 1000.0;
		if (ball == null) Array.Fill(_area, 4 * Math.PI * radiusM * radiusM / grid.Count);
		else
		{
			cancellation.ThrowIfCancellationRequested();
			var areas = ball.ExactCellAreasKm2;
			for (int i = 0; i < grid.Count; i++)
			{
				if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
				_area[i] = areas[i] * 1e6;
			}
		}
		_totalArea = _area.Sum();
		_east = new Vector3[grid.Count];
		_north = new Vector3[grid.Count];
		_neighbors = new Neighbor[grid.Count][];
		_gradient = new ThreadLocal<(double, double)[]>(() => new (double, double)[grid.Count]);
		_inverseDiagonal = new ThreadLocal<double[]>(() => new double[grid.Count]);
		_work = new ThreadLocal<double[][]>(() => Enumerable.Range(0, 8).Select(_ => new double[grid.Count]).ToArray());
		_directFactor = new ThreadLocal<double[]>();
		_directPivots = new ThreadLocal<int[]>();
		var vertexIds = ball?.CellIds.Select(H3.CellToVertexes).ToArray();
		var vertexOwners = vertexIds == null ? null : new Dictionary<ulong, (int A, int B, int C)>();
		if (vertexIds != null)
		{
			for (int i = 0; i < vertexIds.Length; i++)
				foreach (ulong vertex in vertexIds[i])
				{
					if (!vertexOwners.TryGetValue(vertex, out var owners)) owners = (-1, -1, -1);
					if (owners.A < 0) owners.A = i;
					else if (owners.B < 0) owners.B = i;
					else if (owners.C < 0) owners.C = i;
					vertexOwners[vertex] = owners;
				}
		}
		var edges = new System.Collections.Generic.List<Edge>();
		var dynamics = new System.Collections.Generic.List<EdgeDynamics>();

		for (int i = 0; i < grid.Count; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var direction = grid.Dirs[i];
			_north[i] = TangentField.NorthTangent(direction);
			_east[i] = TangentField.EastTangent(direction, _north[i]);
			_neighbors[i] = BuildGradientWeights(grid, i, _east[i], _north[i], radiusM);
		}

		for (int i = 0; i < grid.Count; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var direction = grid.Dirs[i];
			foreach (int j in grid.Neighbors[i])
			{
				if (j <= i) continue;
				var other = grid.Dirs[j];
				var midpoint = (direction + other).Normalized();
				var normal = (other - direction).Normalized();
				double distanceM = radiusM * Math.Atan2(direction.Cross(other).Length(), direction.Dot(other));
				int firstIndex = -1, secondIndex = -1;
				double lengthM = distanceM / Math.Sqrt(3);
				if (ball != null)
				{
					ulong firstId = 0, secondId = 0;
					foreach (ulong vertex in vertexIds[i])
					{
						if (!vertexOwners.TryGetValue(vertex, out var owners)) continue;
						if (owners.A != j && owners.B != j && owners.C != j) continue;
						if (firstId == 0) firstId = vertex;
						else { secondId = vertex; break; }
					}
					if (secondId == 0) throw new InvalidOperationException("An H3 edge must link two shared vertices.");
					firstIndex = ball.VertexIndexOf(firstId);
					secondIndex = ball.VertexIndexOf(secondId);
					var first = ball.Vertices.Positions[firstIndex];
					var second = ball.Vertices.Positions[secondIndex];
					lengthM = radiusM * Math.Atan2(first.Cross(second).Length(), first.Dot(second));
				}
				double f = 2 * 7.2921e-5 * spec.RotationSpeed * (spec.Prograde ? 1 : -1) * midpoint.Y;
				double landFraction = ((grid.Land[i] ? 1.0 : 0.0) + (grid.Land[j] ? 1.0 : 0.0)) / 2;
				double drag = spec.FrictionSurface * (1 + landFraction * (spec.FrictionLandFactor - 1));
				var tangent = midpoint.Cross(normal);
				double terrain = (TerrainMobility(grid.HeightM[i]) + TerrainMobility(grid.HeightM[j])) / 2;
				edges.Add(new Edge(i, j, firstIndex, secondIndex, lengthM, normal));
				dynamics.Add(new EdgeDynamics(distanceM, f, drag, terrain,
					_east[i].Dot(tangent), _north[i].Dot(tangent), _east[j].Dot(tangent), _north[j].Dot(tangent)));
			}
		}
		_edges = edges.ToArray();
		_dynamics = dynamics.ToArray();
		_mobility = new ThreadLocal<(double, double)[]>(() => new (double, double)[_edges.Length]);
		ConfigureMobility(1, false);
	}

	static double TerrainMobility(float heightM)
	{
		double t = Math.Clamp(heightM / 2500d, 0, 1);
		return 1 - 0.45 * t * t * (3 - 2 * t);
	}

	public void ConfigureMobility(double frictionFactor, bool useTerrain)
	{
		var mobility = _mobility.Value;
		for (int i = 0; i < _dynamics.Length; i++)
		{
			var edge = _dynamics[i];
			double drag = edge.Drag * frictionFactor;
			double value = (useTerrain ? edge.TerrainMobility : 1) / (drag * drag + edge.Coriolis * edge.Coriolis);
			mobility[i] = (value * drag / edge.DistanceM, value * edge.Coriolis / 2);
		}
	}

	// Weighted least squares supplies the tangential gradient at the shared edge.
	static Neighbor[] BuildGradientWeights(ClimateGrid grid, int i, Vector3 east, Vector3 north, double radiusM)
	{
		var neighbors = grid.Neighbors[i];
		var offsets = new (int Cell, double X, double Y, double Weight)[neighbors.Length];
		double xx = 0, xy = 0, yy = 0;
		for (int k = 0; k < neighbors.Length; k++)
		{
			int j = neighbors[k];
			var chord = grid.Dirs[j] - grid.Dirs[i];
			double x = chord.Dot(east) * radiusM;
			double y = chord.Dot(north) * radiusM;
			double weight = 1 / (x * x + y * y);
			offsets[k] = (j, x, y, weight);
			xx += weight * x * x;
			xy += weight * x * y;
			yy += weight * y * y;
		}
		var (eastEast, eastNorth, northNorth) = InvertTangentFit(xx, xy, yy);
		var result = new Neighbor[offsets.Length];
		for (int k = 0; k < offsets.Length; k++)
		{
			var o = offsets[k];
			result[k] = new Neighbor(o.Cell, new Vector3(
				(float)(o.Weight * (eastEast * o.X + eastNorth * o.Y)),
				(float)(o.Weight * (eastNorth * o.X + northNorth * o.Y)), 0f));
		}
		return result;
	}

	internal static (double EastEast, double EastNorth, double NorthNorth) InvertTangentFit(double xx, double xy, double yy)
	{
		double trace = xx + yy;
		double determinant = xx * yy - xy * xy;
		if (trace == 0) return (0, 0, 0);
		if (determinant > 1e-5 * trace * trace) return (yy / determinant, -xy / determinant, xx / determinant);
		// A line of synthetic cells observes only one tangent direction.
		double rankOneScale = 1 / (trace * trace);
		return (xx * rankOneScale, xy * rankOneScale, yy * rankOneScale);
	}

	public void SetRelaxation(double fluxScale)
	{
		_fluxScale = fluxScale;
		_directFactor.Value = null;
		var inverseDiagonal = _inverseDiagonal.Value;
		var mobility = _mobility.Value;
		Array.Fill(inverseDiagonal, 1);
		for (int i = 0; i < _edges.Length; i++)
		{
			var edge = _edges[i];
			double diffusion = _fluxScale * edge.LengthM * mobility[i].Normal;
			inverseDiagonal[edge.Left] += diffusion / _area[edge.Left];
			inverseDiagonal[edge.Right] += diffusion / _area[edge.Right];
		}
		for (int i = 0; i < _grid.Count; i++) inverseDiagonal[i] = 1 / inverseDiagonal[i];
	}

	// Compose the gradient, face mobility and divergence into one pressure stencil.
	// Each row acts on pressure differences, so a spatially constant pressure has zero flux.
	internal sealed class PressureStencil
	{
		internal readonly record struct Term(int Cell, double Weight);
		readonly Term[][] _rows;

		internal PressureStencil(Term[][] rows) => _rows = rows;

		internal void Apply(double[] pressure, double[] output)
		{
			for (int cell = 0; cell < _rows.Length; cell++)
			{
				double center = pressure[cell], value = center;
				foreach (var term in _rows[cell]) value += term.Weight * (pressure[term.Cell] - center);
				output[cell] = value;
			}
		}
	}

	internal PressureStencil BuildPressureStencil(CancellationToken cancellation = default)
	{
		var mobility = _mobility.Value;
		var rows = new Dictionary<int, double>[_grid.Count];
		var selfRotation = new (double East, double North)[rows.Length];
		for (int i = 0; i < rows.Length; i++) rows[i] = new Dictionary<int, double>();
		for (int i = 0; i < _edges.Length; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var edge = _edges[i];
			var geometry = _dynamics[i];
			var edgeMobility = mobility[i];
			double lengthScale = _fluxScale * edge.LengthM;
			double leftScale = lengthScale / _area[edge.Left];
			double rightScale = -lengthScale / _area[edge.Right];
			Add(rows[edge.Left], edge.Right, -leftScale * edgeMobility.Normal);
			Add(rows[edge.Right], edge.Left, rightScale * edgeMobility.Normal);
			double leftRotation = leftScale * edgeMobility.Rotation, rightRotation = rightScale * edgeMobility.Rotation;
			// The local gradient is shared by all faces of the cell. Sum its coefficients first.
			selfRotation[edge.Left].East += leftRotation * geometry.LeftEast;
			selfRotation[edge.Left].North += leftRotation * geometry.LeftNorth;
			selfRotation[edge.Right].East += rightRotation * geometry.RightEast;
			selfRotation[edge.Right].North += rightRotation * geometry.RightNorth;
			AddGradient(edge.Left, edge.Right, leftRotation * geometry.RightEast, leftRotation * geometry.RightNorth);
			AddGradient(edge.Right, edge.Left, rightRotation * geometry.LeftEast, rightRotation * geometry.LeftNorth);
		}
		for (int cell = 0; cell < rows.Length; cell++)
			AddGradient(cell, cell, selfRotation[cell].East, selfRotation[cell].North);
		return new PressureStencil(rows.Select(row => row
			.Where(term => term.Value != 0)
			.Select(term => new PressureStencil.Term(term.Key, term.Value)).ToArray()).ToArray());

		void AddGradient(int cell, int center, double east, double north)
		{
			var row = rows[cell];
			double sum = 0;
			foreach (var neighbor in _neighbors[center])
			{
				double weight = east * neighbor.GradientWeight.X + north * neighbor.GradientWeight.Y;
				if (neighbor.Cell != cell) Add(row, neighbor.Cell, weight);
				sum += weight;
			}
			if (center != cell) Add(row, center, -sum);
		}

		static void Add(Dictionary<int, double> row, int cell, double weight)
			=> row[cell] = row.GetValueOrDefault(cell) + weight;
	}

	void BuildGradient(double[] pressure)
	{
		var gradient = _gradient.Value;
		for (int i = 0; i < _grid.Count; i++)
		{
			double east = 0, north = 0;
			foreach (var neighbor in _neighbors[i])
			{
				double difference = pressure[neighbor.Cell] - pressure[i];
				east += difference * neighbor.GradientWeight.X;
				north += difference * neighbor.GradientWeight.Y;
			}
			gradient[i] = (east, north);
		}
	}

	double NormalVelocity(int index, double[] pressure)
	{
		ref readonly var edge = ref _edges[index];
		ref readonly var geometry = ref _dynamics[index];
		var (normal, rotation) = _mobility.Value[index];
		var gradient = _gradient.Value;
		var left = gradient[edge.Left];
		var right = gradient[edge.Right];
		return normal * (pressure[edge.Left] - pressure[edge.Right]) + rotation *
			(left.East * geometry.LeftEast + left.North * geometry.LeftNorth +
			 right.East * geometry.RightEast + right.North * geometry.RightNorth);
	}

	// Phi + tau*c^2*div(U(Phi)) = Phi_target. Each face flux is counted once with opposite signs.
	void Apply(double[] pressure, double[] output)
	{
		BuildGradient(pressure);
		Array.Copy(pressure, output, _grid.Count);
		for (int i = 0; i < _edges.Length; i++)
		{
			ref readonly var edge = ref _edges[i];
			double flux = _fluxScale * edge.LengthM * NormalVelocity(i, pressure);
			output[edge.Left] += flux / _area[edge.Left];
			output[edge.Right] -= flux / _area[edge.Right];
		}
	}

	// Jacobi-preconditioned BiCGSTAB. Latitude-dependent Coriolis makes the operator nonsymmetric.
	public int Solve(double[] target, double[] result, double[] initial = null, double tolerance = ResidualTolerance,
		int iterationLimit = 500, CancellationToken cancellation = default, PressureStencil stencil = null)
	{
		if (_synthetic && _grid.Count <= 128)
		{
			SolveSmallGrid(target, result, cancellation);
			return 1;
		}
		var work = _work.Value;
		var inverseDiagonal = _inverseDiagonal.Value;
		double[] residual = work[0], shadow = work[1], direction = work[2], image = work[3];
		double[] step = work[4], secondImage = work[5], scaledDirection = work[6], scaledStep = work[7];
		Array.Copy(initial ?? target, result, result.Length);
		ApplyEquation(result, image);
		for (int i = 0; i < result.Length; i++) shadow[i] = residual[i] = target[i] - image[i];
		double toleranceSquared = tolerance * tolerance * Dot(target, target);
		if (Dot(residual, residual) <= toleranceSquared) return 0;
		Array.Clear(direction);
		Array.Clear(image);
		double previousProjection = 1, alpha = 1, omega = 1;
		for (int iteration = 1; iteration <= iterationLimit; iteration++)
		{
			cancellation.ThrowIfCancellationRequested();
			double projection = Dot(shadow, residual);
			if (projection == 0 || !double.IsFinite(projection)) break;
			double beta = (projection / previousProjection) * (alpha / omega);
			for (int i = 0; i < result.Length; i++)
			{
				direction[i] = residual[i] + beta * (direction[i] - omega * image[i]);
				scaledDirection[i] = inverseDiagonal[i] * direction[i];
			}
			ApplyEquation(scaledDirection, image);
			alpha = projection / Dot(shadow, image);
			for (int i = 0; i < result.Length; i++)
			{
				step[i] = residual[i] - alpha * image[i];
				result[i] += alpha * scaledDirection[i];
				scaledStep[i] = inverseDiagonal[i] * step[i];
			}
			if (Dot(step, step) <= toleranceSquared) return iteration;
			ApplyEquation(scaledStep, secondImage);
			omega = Dot(secondImage, step) / Dot(secondImage, secondImage);
			if (omega == 0 || !double.IsFinite(omega)) break;
			for (int i = 0; i < result.Length; i++)
			{
				result[i] += omega * scaledStep[i];
				residual[i] = step[i] - omega * secondImage[i];
			}
			if (Dot(residual, residual) <= toleranceSquared) return iteration;
			previousProjection = projection;
		}
		return -1;

		void ApplyEquation(double[] pressure, double[] output)
		{
			if (stencil == null) Apply(pressure, output);
			else stencil.Apply(pressure, output);
		}
	}

	void SolveSmallGrid(double[] target, double[] result, CancellationToken cancellation)
	{
		int n = _grid.Count;
		var work = _work.Value;
		var directFactor = _directFactor.Value;
		var directPivots = _directPivots.Value;
		if (directFactor == null)
		{
			var matrix = new double[n * n];
			var basis = work[0];
			var image = work[1];
			Array.Clear(basis);
			for (int column = 0; column < n; column++)
			{
				cancellation.ThrowIfCancellationRequested();
				basis[column] = 1;
				Apply(basis, image);
				basis[column] = 0;
				for (int row = 0; row < n; row++) matrix[row * n + column] = image[row];
			}
			var pivots = new int[n];
			for (int pivot = 0; pivot < n; pivot++)
			{
				int largest = pivot;
				for (int row = pivot + 1; row < n; row++)
					if (Math.Abs(matrix[row * n + pivot]) > Math.Abs(matrix[largest * n + pivot])) largest = row;
				pivots[pivot] = largest;
				if (largest != pivot)
					for (int column = 0; column < n; column++)
						(matrix[pivot * n + column], matrix[largest * n + column]) =
							(matrix[largest * n + column], matrix[pivot * n + column]);
				for (int row = pivot + 1; row < n; row++)
				{
					double multiplier = matrix[row * n + pivot] /= matrix[pivot * n + pivot];
					for (int column = pivot + 1; column < n; column++)
						matrix[row * n + column] -= multiplier * matrix[pivot * n + column];
				}
			}
			_directFactor.Value = matrix;
			_directPivots.Value = pivots;
			directFactor = matrix;
			directPivots = pivots;
		}
		Array.Copy(target, result, n);
		for (int i = 0; i < n; i++) (result[i], result[directPivots[i]]) = (result[directPivots[i]], result[i]);
		for (int row = 0; row < n; row++)
			for (int column = 0; column < row; column++) result[row] -= directFactor[row * n + column] * result[column];
		for (int row = n - 1; row >= 0; row--)
		{
			for (int column = row + 1; column < n; column++) result[row] -= directFactor[row * n + column] * result[column];
			result[row] /= directFactor[row * n + row];
		}
	}

	double Dot(double[] left, double[] right)
	{
		double sum = 0;
		for (int i = 0; i < left.Length; i++) sum += _area[i] * left[i] * right[i];
		return sum;
	}

	public double RelativeResidual(double[] pressure, double[] target)
	{
		var residual = _work.Value[0];
		Apply(pressure, residual);
		for (int i = 0; i < residual.Length; i++) residual[i] -= target[i];
		double squaredError = Dot(residual, residual);
		return squaredError == 0 ? 0 : Math.Sqrt(squaredError / Dot(target, target));
	}

	public double AreaMean(double[] field)
	{
		double sum = 0;
		for (int i = 0; i < field.Length; i++) sum += _area[i] * field[i];
		return sum / _totalArea;
	}

	public double AreaRms(double[] field) => Math.Sqrt(Dot(field, field) / _totalArea);

}
