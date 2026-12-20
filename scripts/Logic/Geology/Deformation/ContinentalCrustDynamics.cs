using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>按旋转格实际重叠面积搬运陆壳，只在占地重叠处缩短加厚；过厚壳沿邻接面展宽。</summary>
internal sealed class ContinentalCrustDynamics
{
	const double WeakChannelViscosityPaS = 1e19;
	const double NormalChannelViscosityPaS = 1e20;
	const double MaxFluxFraction = .8;
	const double YieldRootFraction = .75;
	readonly int _spreadPasses;
	readonly double _mobilityScale;
	readonly double _confinementKm;
	readonly Ball _ball;
	readonly double[] _areaKm2;
	readonly double _normalKm, _upliftMetersPerKm;
	readonly ContinentalCrustTransport _transport;

	internal ContinentalCrustDynamics(Ball ball, EvolutionSpec spec)
	{
		_ball = ball;
		double spacing = SpatialScale.Of(ball).NeighborCenterKm;
		_areaKm2 = ball.ExactCellAreasKm2.ToArray();
		_normalKm = spec.InitialContinentalThicknessKm;
		_upliftMetersPerKm = spec.IsostaticMetersPerKm(CrustType.Continental);
		// 压力梯度驱动的下地壳相对流动。六邻域平均对应扩散系数 4 D Δt / d²。
		double seconds = spec.StepYears * 365.25 * 86400;
		double densityGradient = spec.ContinentalDensityKgM3 * 9.81 * (_upliftMetersPerKm / 1000);
		_confinementKm = ContinentalCompression.ConfinementKmPerStrain(seconds, densityGradient);
		double scale = 4 * seconds * densityGradient * 1000 / (12 * WeakChannelViscosityPaS * spacing * spacing);
		double maxChannelKm = (.5 + YieldRootFraction) * _normalKm;
		_spreadPasses = (int)Math.Clamp(Math.Ceiling(scale * Math.Pow(maxChannelKm, 3) / MaxFluxFraction), 1, 64);
		_mobilityScale = scale / _spreadPasses;
		_transport = new ContinentalCrustTransport(ball, _areaKm2, _normalKm, spec.RiftBreakupStrain);
	}

	internal ContinentalCrustProjection Advance(PlateMovementResult movement, SculptingCoverage coverage,
		SculptingCrustContact[] contacts, CancellationToken cancellation)
	{
		var previous = movement.Source.Surface;
		var columns = new ContinentalCrustColumn[previous.CellCount];
		var donors = new int[columns.Length];
		Array.Fill(donors, -1);
		if (coverage == null)
		{
			for (int cell = 0; cell < columns.Length; cell++)
			{
				columns[cell] = _transport.SourceColumn(previous, cell);
				if (columns[cell].VolumeKm3 > 0) donors[cell] = cell;
			}
		}
		else
		{
			_transport.Move(movement, columns, donors, coverage, contacts, cancellation);
			ContinentalShortening.Distribute(_ball, columns, _areaKm2, _normalKm, cancellation);
		}

		// 同格陆壳先占据剩余空间；面积最多一格，叠覆双方的体积全部保留。
		var confinement = new double[columns.Length];
		for (int cell = 0; cell < columns.Length; cell++)
		{
			var column = columns[cell];
			double strain = column.AreaKm2 / _areaKm2[cell] - 1;
			if (strain > 1e-9) confinement[cell] = _confinementKm * strain;
			double footprint = Math.Max(column.AreaKm2, column.VolumeKm3 / _normalKm);
			columns[cell] = column with { AreaKm2 = Math.Min(_areaKm2[cell], footprint) };
		}
		Spread(columns, donors, confinement, cancellation);
		return new ContinentalCrustProjection(columns, donors, _areaKm2, _normalKm, _upliftMetersPerKm);
	}

	void Spread(ContinentalCrustColumn[] columns, int[] donors, double[] confinement, CancellationToken cancellation)
	{
		// Only mobile root volume flows. Empty footprint at the receiving margin fills at normal thickness.
		var active = new List<int>();
		var excess = new double[columns.Length];
		for (int cell = 0; cell < columns.Length; cell++)
		{
			excess[cell] = columns[cell].ExcessThicknessKm(_normalKm, _areaKm2[cell]);
			if (excess[cell] > 0) active.Add(cell);
		}
		if (active.Count == 0) return;
		// Jacobi fluxes use one frozen thickness field. For each donor the sum cannot exceed its root.
		double[] delta = new double[columns.Length];
		var touched = new List<int>();
		var marked = new bool[columns.Length];
		for (int pass = 0; pass < _spreadPasses && active.Count > 0; pass++)
		{
			cancellation.ThrowIfCancellationRequested();
			foreach (int cell in active)
			{
				Touch(cell);
				int[] neighbors = _ball.CellNeighbors[cell];
				double channelKm = .5 * _normalKm + Math.Min(excess[cell], YieldRootFraction * _normalKm);
				// 新形成的山根不能立刻按最弱通道流动。随增厚逐渐提高流动性。
				double rootFraction = PlateMaterialFailure.RootWeakeningFraction(excess[cell], _normalKm);
				double normalMobility = WeakChannelViscosityPaS / NormalChannelViscosityPaS;
				double weakening = normalMobility + (1 - normalMobility) * rootFraction;
				double mobility = Math.Min(MaxFluxFraction, weakening * _mobilityScale * channelKm * channelKm * channelKm);
				foreach (int neighbor in neighbors)
				{
					double difference = excess[cell] - excess[neighbor] - confinement[cell];
					if (difference <= 0) continue;
					double volume = mobility * difference * Math.Min(_areaKm2[cell], _areaKm2[neighbor]) / neighbors.Length;
					delta[cell] -= volume;
					delta[neighbor] += volume;
					Touch(neighbor);
					if (donors[neighbor] < 0 && volume > 0)
					{
						donors[neighbor] = donors[cell];
						columns[neighbor] = columns[neighbor] with { ProvinceId = columns[cell].ProvinceId };
					}
				}
			}
			active.Clear();
			foreach (int cell in touched)
			{
				var old = columns[cell];
				double area = Math.Min(_areaKm2[cell], old.AreaKm2 + Math.Max(0, delta[cell]) / _normalKm);
				columns[cell] = old with { AreaKm2 = area, VolumeKm3 = old.VolumeKm3 + delta[cell] };
				excess[cell] = columns[cell].ExcessThicknessKm(_normalKm, _areaKm2[cell]);
				if (excess[cell] > 0) active.Add(cell);
				marked[cell] = false;
				delta[cell] = 0;
			}
			touched.Clear();
		}

		CollapseOverthickRoots(columns, donors, cancellation);

		void Touch(int cell)
		{
			if (marked[cell]) return;
			marked[cell] = true;
			touched.Add(cell);
		}
	}

	void CollapseOverthickRoots(ContinentalCrustColumn[] columns, int[] donors, CancellationToken cancellation)
		=> ContinentalRootCollapse.Redistribute(_ball, columns, _areaKm2, donors, _normalKm,
			YieldRootFraction * _normalKm, cancellation);
}
