using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;

namespace World.Logic;

/// <summary>Material-following damage and thickness-dependent membrane rigidity, in sculpting-round units.</summary>
internal static class PlateMaterialFailure
{
	internal const float YieldStrainPerRound = .04f;
	internal const float FailureDamage = .9f;
	const float DamageGrowthPerRound = .2f;

	/// <summary>板内重力响应和下地壳流动采用相同的弱化进度，各自使用不同的黏度范围。</summary>
	internal static double RootWeakeningFraction(double anomalyKm, double normalThicknessKm)
		=> Math.Clamp(anomalyKm / (.5 * normalThicknessKm), 0, 1);

	/// <summary>陆壳仍能传递拉力的比例。用剥蚀前壳厚估计伸展，避免把剥蚀误作张裂。</summary>
	internal static double TensileContinuity(SculptingSurfaceState surface, int cell,
		EvolutionSpec material, float damage)
	{
		if (surface.CrustTypes[cell] != CrustType.Continental || damage >= FailureDamage) return 0;
		double intact = 1 - damage / FailureDamage;
		if (surface.ContinentalCrust == null) return intact;
		var column = surface.ContinentalCrust[cell];
		double rock = column.PreErosionBedrockKm3;
		if (column.AreaKm2 <= 0 || rock <= 0) return 0;
		double extension = Math.Max(0, column.AreaKm2 * material.InitialContinentalThicknessKm / rock - 1);
		return intact * Math.Max(0, 1 - extension / material.RiftBreakupStrain);
	}

	internal static float[] Transport(PlateDamageState previous, IReadOnlyList<int> samples,
		SculptingCoverage coverage, IReadOnlyList<SculptingCrustContact> contacts, CancellationToken cancellation)
	{
		var result = new float[samples.Count];
		if (previous == null) return result;
		if (previous.Values.Count != samples.Count) throw new ArgumentException("Damage and surface grids differ.");
		for (int cell = 0; cell < samples.Count; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			int sample = samples[cell];
			if (sample >= 0) result[cell] = previous.Values[sample];
			else if (contacts[cell] == SculptingCrustContact.ContinentalStretch && coverage?.Openings[cell] is { } opening)
				result[cell] = .5f * (previous.Values[opening.First] + previous.Values[opening.Second]);
		}
		return result;
	}

	internal static double[] Rigidity(SculptingSurfaceState surface, EvolutionSpec material, float[] damage)
	{
		var result = new double[surface.CellCount];
		for (int cell = 0; cell < result.Length; cell++)
		{
			double thickness = surface.CrustTypes[cell] == CrustType.Continental
				? material.InitialContinentalThicknessKm : material.InitialOceanicThicknessKm;
			if (surface.CrustTypes[cell] == CrustType.Continental && surface.ContinentalCrust != null)
			{
				var column = surface.ContinentalCrust[cell];
				if (column.AreaKm2 > 0) thickness = column.VolumeKm3 / column.AreaKm2;
			}
			result[cell] = Math.Clamp(thickness / material.InitialContinentalThicknessKm, .1, 8) * (1 - .7 * damage[cell]);
		}
		return result;
	}

	internal static void Accumulate(float[] damage, PlateStressSolver.Field field, CancellationToken cancellation)
	{
		if (!field.Converged) return;
		for (int cell = 0; cell < damage.Length; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			float ratio = field.Stresses[field.NodeOfCell[cell]].Tensile / YieldStrainPerRound;
			damage[cell] = Math.Clamp(damage[cell] + DamageGrowthPerRound * Math.Max(0, ratio - 1), 0, 1);
		}
	}
}
