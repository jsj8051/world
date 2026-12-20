using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>沿真实地形的下降路径下切并搬运泥沙，洼地就地沉积，河口与相邻海床分担入海泥沙。</summary>
internal sealed class SculptingErosion
{
	const double ReferenceSlope = .005;
	const double ReferenceRunoffMmKm2 = 10_000_000;
	readonly Ball _ball;
	readonly double[] _areasKm2;
	readonly EstuaryDeposition _estuary;
	readonly double _maximumCutM, _cutFraction, _deposition;
	readonly double _flowExponent;
	readonly int _passes;
	readonly double _neighborMeters;

	internal SculptingErosion(Ball ball, TerrainSpec spec, long stepYears)
	{
		if (stepYears <= 0) throw new ArgumentOutOfRangeException(nameof(stepYears));
		_ball = ball;
		_areasKm2 = ball.ExactCellAreasKm2.ToArray();
		_estuary = new EstuaryDeposition(ball, _areasKm2);
		_neighborMeters = SpatialScale.Of(ball).NeighborCenterKm * 1000;
		// 雕刻期把配置深度视为每百万年每遍的预算，保留默认十万年步长下的原有下切上限。
		_maximumCutM = Math.Max(0, spec.ErosionDepthM) * TerrainManager.HeightScale(spec) * (stepYears / 1e6);
		_cutFraction = Math.Clamp(spec.ErosionMaxCutFraction, 0, 1);
		_deposition = Math.Clamp(spec.ErosionDeposition, 0, 1);
		_flowExponent = Math.Max(0, spec.ErosionExponent);
		_passes = Math.Max(0, spec.ErosionSteps);
	}

	internal void Apply(float[] heights, ContinentalCrustColumn[] columns, float seaLevelM, IReadOnlyList<float> localRunoffMm,
		CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		if (_passes == 0 || _maximumCutM == 0 || _cutFraction == 0) return;
		if (localRunoffMm == null) throw new ArgumentNullException(nameof(localRunoffMm));
		if (heights.Length != _areasKm2.Length || localRunoffMm.Count != heights.Length || columns.Length != heights.Length)
			throw new ArgumentException("侵蚀地形与径流必须和网格等长");
		var buffers = new SedimentTransportBuffers(heights.Length);
		for (int pass = 0; pass < _passes; pass++)
			TransportSediment(heights, columns, seaLevelM, localRunoffMm, buffers, cancellation);
	}

	void TransportSediment(float[] heights, ContinentalCrustColumn[] columns, float seaLevelM, IReadOnlyList<float> localRunoffMm,
		SedimentTransportBuffers buffers, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		// 每遍下切都会改变流向。这里只需要新拓扑，径流和泥沙在下方共同累积。
		var routing = new HydrologyFlowTopology(_ball, heights, seaLevelM);
		int count = heights.Length;
		buffers.BeginPass();
		var upstreamCount = buffers.UpstreamCount;
		var runoff = buffers.Runoff;
		var sedimentKm3 = buffers.SedimentKm3;
		var changed = buffers.ChangedHeightM;
		var upstreamCeiling = buffers.UpstreamCeilingM;
		for (int cell = 0; cell < count; cell++)
		{
			changed[cell] = heights[cell];
			runoff[cell] = routing.IsOcean[cell] ? 0 : localRunoffMm[cell] * _areasKm2[cell];
			int downstream = routing.Downstream[cell];
			if (downstream >= 0) upstreamCount[downstream]++;
		}
		// 严格下降的单流向保证每格至多入队一次。海格只在有上游汇入时才需处理。
		var ready = buffers.Ready;
		int tail = 0;
		for (int cell = 0; cell < count; cell++)
			if (upstreamCount[cell] == 0 && !routing.IsOcean[cell]) ready[tail++] = cell;
		Action<int, double> deposit = Deposit;
		for (int head = 0; head < tail; head++)
		{
			if ((head & 1023) == 0) cancellation.ThrowIfCancellationRequested();
			int cell = ready[head];
			int downstream = routing.Downstream[cell];
			if (downstream < 0)
			{
				if (sedimentKm3[cell] <= 0) continue;
				if (heights[cell] <= seaLevelM)
					_estuary.Distribute(cell, sedimentKm3[cell], heights, seaLevelM, deposit);
				else Deposit(cell, sedimentKm3[cell]);
				continue;
			}

			double drop = heights[cell] - heights[downstream];
			double slope = drop / _neighborMeters;
			// mm * km² supplies an area-weighted runoff proxy. 1000 mm over 10000 km² is the reference.
			double flow = Math.Pow(Math.Min(1, runoff[cell] / ReferenceRunoffMmKm2), _flowExponent);
			if (runoff[cell] <= 0) flow = 0;
			double cut = Math.Min(_maximumCutM * flow * Math.Min(1, slope / ReferenceSlope),
				_cutFraction * Math.Min(drop, heights[cell] - seaLevelM));
			// 固体预算使用双精度 km³。先冲刷已有沉积层，不可从空库存凭空生成泥沙。
			double removed = Math.Min(columns[cell].SolidVolumeKm3, Math.Max(0, cut) * _areasKm2[cell] / 1000);
			columns[cell] = columns[cell].Excavate(removed);
			changed[cell] -= 1000 * removed / _areasKm2[cell];
			double carried = sedimentKm3[cell] + removed;
			double deposited = carried * _deposition / (1 + slope / ReferenceSlope);
			// 沉积后仍低于所有上游支流，避免一次搬运把河道堵成反坡。
			double ceiling = MathF.BitDecrement((float)upstreamCeiling[cell]);
			double room = Math.Max(0, ceiling - changed[cell]) * _areasKm2[cell] / 1000;
			deposited = Math.Min(deposited, room);
			Deposit(cell, deposited);
			sedimentKm3[downstream] += carried - deposited;
			runoff[downstream] += runoff[cell];
			upstreamCeiling[downstream] = Math.Min(upstreamCeiling[downstream], changed[cell]);
			if (--upstreamCount[downstream] == 0) ready[tail++] = downstream;
		}
		for (int cell = 0; cell < count; cell++) heights[cell] = (float)changed[cell];

		void Deposit(int cell, double volumeKm3)
		{
			var column = columns[cell];
			columns[cell] = column with { SedimentKm3 = column.SedimentKm3 + volumeKm3 };
			changed[cell] += 1000 * volumeKm3 / _areasKm2[cell];
		}
	}
}
