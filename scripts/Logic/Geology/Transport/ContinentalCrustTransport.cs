using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>由同一组球面重叠面积计算覆盖和陆壳搬运，避免将原有洋面误算为张裂空缺。</summary>
internal sealed class ContinentalCrustTransport(Ball ball, double[] areaKm2, double normalKm, double breakupStrain)
{
	readonly SphericalCellOverlap _geometry = new(ball);
	readonly record struct Share(int Source, int Target, double Fraction);

	internal ContinentalCrustColumn SourceColumn(SculptingSurfaceState previous, int cell)
	{
		if (previous.ContinentalCrust != null) return previous.ContinentalCrust[cell];
		double area = previous.CrustTypes[cell] == CrustType.Continental ? areaKm2[cell] : 0;
		return new ContinentalCrustColumn(area, area * normalKm, previous.CrustProvinceIds[cell]);
	}

	internal void Move(PlateMovementResult movement, ContinentalCrustColumn[] columns, int[] donors,
		SculptingCoverage coverage, SculptingCrustContact[] contacts, CancellationToken cancellation)
	{
		var previous = movement.Source.Surface;
		var shares = ProjectFootprints(new SculptingMotionSampler(ball, movement), cancellation);
		var covered = new double[columns.Length];
		foreach (var batch in shares)
		{
			cancellation.ThrowIfCancellationRequested();
			foreach (var share in batch) covered[share.Target] += areaKm2[share.Source] * share.Fraction;
		}
		var stretch = ContinentalExtension.Resolve(previous, areaKm2, covered, coverage.Openings, contacts, cancellation);
		double breakupKm = normalKm / (1 + breakupStrain);
		stretch.LimitShoreStrain(previous.ContinentalCrust, normalKm, breakupKm);
		var largestShare = new double[columns.Length];
		foreach (var batch in shares)
		{
			cancellation.ThrowIfCancellationRequested();
			foreach (var share in batch)
			{
				var source = SourceColumn(previous, share.Source);
				// 表层物质按足迹搬运，洋底格也可携带沉积物。深部拉伸只分配基岩。
				if (source.SedimentKm3 > 0 || source.ErodedBedrockKm3 > 0)
				{
					var target = columns[share.Target];
					columns[share.Target] = target with
					{
						SedimentKm3 = target.SedimentKm3 + source.SedimentKm3 * share.Fraction,
						ErodedBedrockKm3 = target.ErodedBedrockKm3 + source.ErodedBedrockKm3 * share.Fraction
					};
				}
				if (source.VolumeKm3 == 0) continue;
				double area = source.AreaKm2 * share.Fraction;
				double volume = source.VolumeKm3 * share.Fraction / (1 + stretch.ShoreStrain[share.Source]);
				Deposit(share.Source, share.Target, area, volume, source.ProvinceId);
			}
		}
		foreach (var share in stretch.Transfers)
		{
			var source = SourceColumn(previous, share.Shore);
			var (area, volume) = share.Allocate(source, stretch.ShoreStrain[share.Shore], breakupKm);
			if (volume > 0) Deposit(share.Shore, share.Cell, area, volume, source.ProvinceId);
		}
		stretch.ApplyLocalExpansion(columns, breakupKm);
		ContinentalRiftStrain.Distribute(ball, previous, columns, areaKm2, normalKm,
			stretch.LocalExpansion, coverage.Openings, cancellation);
		ShortenOverridingMargin(movement, shares, covered, columns, donors, cancellation);

		void Deposit(int source, int cell, double area, double volume, int province)
		{
			var old = columns[cell];
			if (volume > largestShare[cell])
			{
				largestShare[cell] = volume;
				donors[cell] = source;
			}
			else province = old.ProvinceId;
			columns[cell] = old with { AreaKm2 = old.AreaKm2 + area, VolumeKm3 = old.VolumeKm3 + volume, ProvinceId = province };
		}
	}

	// 接触按两种材料实际占据的面积结算。先完成本轮伸展，避免同一份挤入的基岩又被张开格摊薄。
	void ShortenOverridingMargin(PlateMovementResult movement, List<Share>[] shares, double[] covered,
		ContinentalCrustColumn[] columns, int[] donors, CancellationToken cancellation)
	{
		var previous = movement.Source.Surface;
		var subduction = new SubductionShortening(ball, movement, areaKm2);
		foreach (var batch in shares)
		{
			cancellation.ThrowIfCancellationRequested();
			foreach (var share in batch)
			{
				int cell = share.Target;
				if (covered[cell] <= areaKm2[cell] * (1 + 1e-9) || donors[cell] < 0) continue;
				double ocean = areaKm2[share.Source] - SourceColumn(previous, share.Source).AreaKm2;
				if (ocean > 0) subduction.RecordOceanFootprint(cell, share.Source, donors[cell], ocean * share.Fraction);
			}
		}
		subduction.TransferBedrock(columns, donors, covered, cancellation);
	}

	// Parallel geometry, deterministic reduction in source order. Both ocean and continent occupy space.
	List<Share>[] ProjectFootprints(SculptingMotionSampler motion, CancellationToken cancellation)
	{
		const int batchSize = 256;
		int count = areaKm2.Length;
		var batches = new List<Share>[(count + batchSize - 1) / batchSize];
		var options = new ParallelOptions { CancellationToken = cancellation };
		Parallel.For(0, batches.Length, options, _geometry.CreateWorker, (batch, _, geometry) =>
		{
			var overlaps = new List<SphericalCellOverlap.Overlap>(8);
			var result = batches[batch] = new List<Share>(batchSize * 5);
			int end = Math.Min((batch + 1) * batchSize, count);
			for (int source = batch * batchSize; source < end; source++)
			{
				geometry.Project(source, motion.SourceRotation(source), overlaps);
				double area = geometry.CellArea(source);
				foreach (var part in overlaps) result.Add(new Share(source, part.Cell, part.Area / area));
			}
			return geometry;
		}, _ => { });
		return batches;
	}
}
