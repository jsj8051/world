using System;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>以已累积的缩短估计逆冲带的局部化程度。仅影响后续挤压，不改变张裂和板内刚度。</summary>
internal static class ContinentalCompression
{
	// 已增厚的缝合带优先沿原有逆冲面继续缩短。参数为模型假设，保留残余摩擦。
	const double CharacteristicStrain = .06;
	const double ResidualResistance = .18;

	// 用未裁切的实际面积缩短估计围压 2ηε̇，换算为可抵消的壳厚差。
	// 无局部缩短时，旧山根可自由松弛。该项只限制相对流动，不再次扣减已求得的位移。
	internal static double ConfinementKmPerStrain(double seconds, double pressureGradientPaPerM)
	{
		const double EffectiveViscosityPaS = 3e22;
		return 2 * EffectiveViscosityPaS / (seconds * pressureGradientPaPerM * 1000);
	}

	internal static double DistributedFraction(double previousRootKm, double normalKm)
	{
		double strain = Math.Max(0, previousRootKm) / normalKm;
		double ratio = strain / CharacteristicStrain;
		return 1 / (1 + ratio * ratio);
	}

	internal static double ContactResistance(Ball ball, SculptingSurfaceState surface, int first, int second, double normalKm)
	{
		if (surface.ContinentalCrust == null) return 1;
		// 区域性厚壳本身仍然坚固。仅把相对同板腹地集中的增厚作为缝合带证据。
		double root = Math.Max(LocalRoot(first), LocalRoot(second));
		return ResidualResistance + (1 - ResidualResistance) * DistributedFraction(root, normalKm);

		double LocalRoot(int cell)
		{
			var column = surface.ContinentalCrust[cell];
			if (column.AreaKm2 <= 0) return 0;
			double thickness = column.VolumeKm3 / column.AreaKm2;
			if (thickness <= normalKm) return 0;
			double background = thickness;
			foreach (int other in ball.CellNeighbors[cell])
			{
				if (surface.PlateOfCell[other] != surface.PlateOfCell[cell]
					|| surface.CrustTypes[other] != CrustType.Continental) continue;
				var neighbor = surface.ContinentalCrust[other];
				if (neighbor.AreaKm2 > 0) background = Math.Min(background, neighbor.VolumeKm3 / neighbor.AreaKm2);
			}
			return thickness - Math.Max(background, normalKm);
		}
	}
}
