using System.Collections.Generic;
using World.Data;

namespace World.Logic;

/// <summary>将本轮陆壳库存投影为地表壳型、来源省和浮力支撑的海拔。</summary>
internal sealed class ContinentalCrustProjection(ContinentalCrustColumn[] material, int[] donors,
	double[] areas, double normalKm, double upliftMetersPerKm)
{
	internal ContinentalCrustColumn[] Material => material;

	// 领地按累计转角跨格，陆壳逐轮移动。交接时要追溯本轮实际占主导的陆壳来源。
	internal int DominantSource(int cell) => donors[cell];

	internal float[] ProjectSurface(SculptingSurfaceState previous, SculptingSurfaceGaps.Columns surface,
		SculptingCrustContact[] contacts, bool[] missingElevations, float oceanDepthM, IReadOnlyList<int> samples)
	{
		var heights = new float[material.Length];
		for (int cell = 0; cell < heights.Length; cell++)
		{
			int sample = samples[cell];
			if (sample >= 0) ReconcileMargin(cell, sample);
			else if (contacts[cell] == SculptingCrustContact.ContinentalStretch && material[cell].AreaKm2 == 0)
			{
				contacts[cell] = SculptingCrustContact.OceanSpreading;
				surface.CrustTypes[cell] = CrustType.Oceanic;
				surface.ProvinceIds[cell] = -1;
				surface.Heights[cell] = previous.SeaLevelM - oceanDepthM;
			}
			// 新生洋底已有海床深度剖面。边缘重叠的少量陆壳仍在库存中，不给洋底叠加陆壳沉降。
			double anomalyKm = contacts[cell] == SculptingCrustContact.OceanSpreading
				? 0 : material[cell].ThicknessAnomalyKm(normalKm, areas[cell]);
			double sedimentKm = material[cell].SedimentKm3 / areas[cell];
			heights[cell] = surface.Heights[cell] + (float)((anomalyKm + sedimentKm) * upliftMetersPerKm);
		}
		return heights;

		// 新裂带沿用两岸判定。已有海岸在接近半格覆盖时保留上轮壳型，避免离散采样反复翻转。
		void ReconcileMargin(int cell, int sample)
		{
			double coverage = material[cell].AreaKm2 / areas[cell];
			bool wasLandCrust = surface.CrustTypes[cell] == CrustType.Continental;
			if (wasLandCrust ? coverage >= .4 : coverage <= .6) return;
			double oldCoverage = previous.ContinentalCrust == null ? (wasLandCrust ? 1 : 0)
				: previous.ContinentalCrust[sample].AreaKm2 / areas[sample];
			if (!wasLandCrust && (oldCoverage > .6 || material[cell].VolumeKm3 > normalKm * areas[cell]))
			{
				int donor = donors[cell];
				surface.CrustTypes[cell] = CrustType.Continental;
				surface.ProvinceIds[cell] = material[cell].ProvinceId;
				surface.Heights[cell] = donor >= 0 && previous.CrustTypes[donor] == CrustType.Continental
					? previous.BaseHeightM[donor] : previous.SeaLevelM;
			}
			else if (wasLandCrust && oldCoverage < .4)
			{
				surface.CrustTypes[cell] = CrustType.Oceanic;
				surface.ProvinceIds[cell] = -1;
				surface.Heights[cell] = previous.SeaLevelM - (float)(1 - coverage) * oceanDepthM;
			}
			else return;
			contacts[cell] = SculptingCrustContact.None;
			missingElevations[cell] = true;
		}
	}
}
