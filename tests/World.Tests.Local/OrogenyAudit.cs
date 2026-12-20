using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;
using SculptingResult = World.Data.WorldSculptingRoundResult<World.Data.WorldSculptingState, World.Data.WorldSculptingModuleOutput>;

namespace World.Tests;

/// <summary>只读本轮输出，在独立数组上重放裁切前足迹和载荷响应。</summary>
internal sealed class OrogenyAudit(Ball ball, WorldSpec spec, double[] areas)
{
	readonly double _normal = spec.Evolution.InitialContinentalThicknessKm;
	readonly double _uplift = spec.Evolution.IsostaticMetersPerKm(CrustType.Continental);
	readonly PlateLoadFlexure _flexure = new(ball, spec.Evolution);
	readonly ContinentalCrustTransport _transport = new(ball, areas, spec.Evolution.InitialContinentalThicknessKm,
		spec.Evolution.RiftBreakupStrain);

	internal sealed record Collision(double CrossPlateOverlapKm2, double SinglePlateOverlapKm2);
	internal sealed record ShorteningBudget(Collision DirectCollision, double AllOverlapKm2, double NewRootKm3,
		double PeakBeforeSharingKm, double PeakAfterSharingKm);
	internal sealed record RootInventory(double RootKm3, double PeakKm, double VolumeWeightedKm);
	internal sealed record ColumnHeight(string Cell, int Plate, string Crust, double BaseM, double RootKm,
		double BedrockM, double SedimentM, double OtherProjectionM, double ReliefM, float FlexureM,
		double WithoutFlexureM, float BeforeErosionM, double HeightM);
	internal sealed record ElevationBudget(ColumnHeight Highest, ColumnHeight Thickest, ColumnHeight HighestWithoutFlexure,
		float PeakBeforeErosionM, double HighlandKm2, double MountainKm2, double MountainWithoutFlexureKm2,
		double MountainBeforeErosionKm2, double MaxResidualM);
	internal sealed record Budget(ShorteningBudget Shortening, RootInventory AfterTransport, double ArcAddedKm3,
		RootInventory BeforeErosion, RootInventory Final, ElevationBudget Elevation);

	internal Budget Measure(SculptingResult round)
	{
		var motion = round.Data.Read<PlateMovementResult>(PlateMovementModule.ModuleId);
		var moved = round.Data.Read<SculptingSurfaceTransportModule.Result>(SculptingSurfaceTransportModule.ModuleId);
		var terrain = round.Data.Read<SculptingTerrainModule.Result>(SculptingTerrainModule.ModuleId);
		var final = round.Candidate.Surface;
		return new(MeasureShortening(motion, moved), Roots(moved.Surface), terrain.AddedKm3,
			Roots(terrain.Surface), Roots(final), MeasureElevation(moved, terrain, final));
	}

	ContinentalCrustColumn[] ReplayTransport(PlateMovementResult motion, SculptingSurfaceTransportModule.Result moved)
	{
		// 最终接触类型可能已经由岸线投影重分类，伸展结算需使用最初的缺口分类。
		var contacts = new SculptingCrustContact[areas.Length];
		var samples = SculptingSurfaceSampling.Resolve(ball, moved.Coverage, contacts, default);
		float oceanDepth = Math.Max(1f, moved.Surface.SeaLevelM - spec.Terrain.RidgeCrestDepthM * TerrainManager.HeightScale(spec.Terrain));
		SculptingSurfaceGaps.Classify(ball, new SculptingSurfaceGaps.Columns(areas.Length), moved.Coverage, samples,
			motion.Source.Surface, contacts, oceanDepth, default);
		var columns = new ContinentalCrustColumn[areas.Length];
		var donors = new int[areas.Length];
		Array.Fill(donors, -1);
		_transport.Move(motion, columns, donors, moved.Coverage, contacts, default);
		return columns;
	}

	ShorteningBudget MeasureShortening(PlateMovementResult motion, SculptingSurfaceTransportModule.Result moved)
	{
		if (moved.Coverage == null) return null;
		var columns = ReplayTransport(motion, moved);
		double overlap = 0, added = 0, peak = 0, total = 0;
		for (int i = 0; i < columns.Length; i++)
		{
			var c = columns[i];
			total += c.VolumeKm3;
			double excess = Math.Max(0, c.VolumeKm3 - areas[i] * _normal);
			peak = Math.Max(peak, excess / areas[i]);
			double extra = c.AreaKm2 - areas[i];
			if (extra <= areas[i] * 1e-9) continue;
			overlap += extra;
			added += Math.Min(extra * _normal, excess);
		}
		if (Math.Abs(total - moved.Surface.ContinentalCrust.Sum(c => c.VolumeKm3)) > 1e-9 * total)
			throw new InvalidOperationException("山根分摊和展宽前后基岩不守恒");
		ContinentalShortening.Distribute(ball, columns, areas, _normal, default);
		double distributedPeak = 0;
		for (int i = 0; i < columns.Length; i++)
			distributedPeak = Math.Max(distributedPeak, columns[i].VolumeKm3 / areas[i] - _normal);
		return new(MeasureCollisionFootprints(motion), overlap, added, peak, distributedPeak);
	}

	// 先分别裁切每块板的投影，排除单板内部超额。只使用源陆壳格，伸展与上盘转移尚未发生。
	Collision MeasureCollisionFootprints(PlateMovementResult motion)
	{
		var source = motion.Source.Surface;
		var geometry = new SphericalCellOverlap(ball);
		var sampler = new SculptingMotionSampler(ball, motion);
		var overlaps = new List<SphericalCellOverlap.Overlap>();
		var local = new double[areas.Length];
		var foreign = new Dictionary<(int Cell, int Plate), double>();
		for (int i = 0; i < areas.Length; i++)
		{
			if (source.CrustTypes[i] != CrustType.Continental) continue;
			var column = _transport.SourceColumn(source, i);
			if (column.VolumeKm3 <= 0) continue;
			geometry.Project(i, sampler.SourceRotation(i), overlaps);
			foreach (var part in overlaps)
			{
				double area = column.AreaKm2 * part.Area / geometry.CellArea(i);
				int plate = source.PlateOfCell[i];
				if (plate == source.PlateOfCell[part.Cell]) local[part.Cell] += area;
				else
				{
					var key = (part.Cell, plate);
					foreign[key] = foreign.GetValueOrDefault(key) + area;
				}
			}
		}
		double mixed = 0, single = 0;
		for (int i = 0; i < areas.Length; i++) single += Math.Max(0, local[i] - areas[i]);
		foreach (var ((cell, _), footprint) in foreign)
		{
			single += Math.Max(0, footprint - areas[cell]);
			double sum = Math.Min(local[cell], areas[cell]) + Math.Min(footprint, areas[cell]);
			mixed += Math.Max(0, sum - areas[cell]);
			local[cell] = sum;
		}
		return new(mixed, single);
	}

	RootInventory Roots(SculptingSurfaceState surface)
	{
		double volume = 0, peak = 0, moment = 0;
		for (int i = 0; i < areas.Length; i++)
		{
			var c = surface.ContinentalCrust[i];
			double excess = Math.Max(0, c.VolumeKm3 - c.AreaKm2 * _normal);
			volume += excess;
			peak = Math.Max(peak, excess / areas[i]);
			moment += excess * excess / areas[i];
		}
		return new(volume, peak, volume > 0 ? moment / volume : 0);
	}

	ElevationBudget MeasureElevation(SculptingSurfaceTransportModule.Result moved, SculptingTerrainModule.Result terrain,
		SculptingSurfaceState final)
	{
		// 重建侵蚀前剖面，把本轮最终载荷的一次求解与生产路径的分步挠曲交叉核对。
		var projected = moved.Surface.HeightM.ToArray();
		for (int i = 0; i < areas.Length; i++)
			projected[i] += (float)((terrain.Surface.ContinentalCrust[i].VolumeKm3
				- moved.Surface.ContinentalCrust[i].VolumeKm3) * _uplift / areas[i]);
		var relief = SculptingRelief.Apply(ball, spec.Terrain, projected, moved, terrain.Plate.Boundaries,
			terrain.Plate.Boundary, spec.Evolution.ActiveSpeedKmPerMa, default);
		var flex = new float[areas.Length];
		_flexure.Apply(final, flex, null, default);
		int highest = 0, thickest = 0, localPeak = 0;
		double maxRoot = double.NegativeInfinity, maxLocal = double.NegativeInfinity, residual = 0;
		double mountains = 0, localMountains = 0, beforeErosion = 0, highlands = 0;
		for (int i = 0; i < areas.Length; i++)
		{
			var c = final.ContinentalCrust[i];
			double root = c.ThicknessAnomalyKm(_normal, areas[i]);
			double exchange = c.SurfaceLoadKm3 - terrain.Surface.ContinentalCrust[i].SurfaceLoadKm3;
			double local = projected[i] + exchange * _uplift / areas[i] - final.SeaLevelM;
			double height = final.HeightM[i] - final.SeaLevelM;
			residual = Math.Max(residual, Math.Abs(local + flex[i] - height));
			if (root > maxRoot) { maxRoot = root; thickest = i; }
			if (local > maxLocal) { maxLocal = local; localPeak = i; }
			if (final.HeightM[i] > final.HeightM[highest]) highest = i;
			if (local >= 1800) localMountains += areas[i];
			if (terrain.Surface.HeightM[i] - final.SeaLevelM >= 1800) beforeErosion += areas[i];
			if (height >= 1800) mountains += areas[i];
			if (height >= 900) highlands += areas[i];
		}
		if (!double.IsFinite(residual) || residual > .05)
			throw new InvalidOperationException($"重建高程与实际地表相差 {residual} m");
		return new(At(highest), At(thickest), At(localPeak), terrain.Surface.HeightM.Max() - final.SeaLevelM,
			highlands, mountains, localMountains, beforeErosion, residual);

		ColumnHeight At(int i)
		{
			var c = final.ContinentalCrust[i];
			double root = c.ThicknessAnomalyKm(_normal, areas[i]);
			double sediment = c.SedimentKm3 * _uplift / areas[i];
			double height = final.HeightM[i] - final.SeaLevelM;
			double profile = relief?[i] ?? 0;
			double baseline = moved.Surface.BaseHeightM[i] - final.SeaLevelM;
			double other = height - flex[i] - profile - baseline - root * _uplift - sediment;
			return new(ball.CellIds[i].ToString("x"), final.PlateOfCell[i], final.CrustTypes[i].ToString(),
				baseline, root, root * _uplift, sediment, other, profile, flex[i], height - flex[i],
				terrain.Surface.HeightM[i] - final.SeaLevelM, height);
		}
	}
}
