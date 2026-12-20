using System;
using System.Collections.Generic;
using System.Linq;

namespace World.Data;

/// <summary>完整轮提交的有限水库存，单位 km³。陆地分别保存土壤、地下水与洼地水，天空合并水汽和云水。</summary>
internal sealed class PlanetWaterState
{
	internal double OceanKm3 { get; }
	internal IReadOnlyList<double> SoilKm3 { get; }
	internal IReadOnlyList<double> StandingKm3 { get; }
	internal IReadOnlyList<double> SkyKm3 { get; }
	internal IReadOnlyList<double> GroundwaterKm3 { get; }
	internal double TotalKm3 { get; }

	internal PlanetWaterState(double oceanKm3, IEnumerable<double> soilKm3, IEnumerable<double> skyKm3,
		IEnumerable<double> groundwaterKm3 = null, IEnumerable<double> standingKm3 = null)
	{
		double[] soil = soilKm3.ToArray(), sky = skyKm3.ToArray();
		double[] groundwater = groundwaterKm3?.ToArray() ?? new double[soil.Length];
		double[] standing = standingKm3?.ToArray() ?? new double[soil.Length];
		if (standing.Length != soil.Length || standing.Any(v => !double.IsFinite(v) || v < 0)
			|| groundwater.Length != soil.Length || groundwater.Any(v => !double.IsFinite(v) || v < 0)
			|| soil.Length != sky.Length || !double.IsFinite(oceanKm3) || oceanKm3 < 0
			|| soil.Any(v => !double.IsFinite(v) || v < 0) || sky.Any(v => !double.IsFinite(v) || v < 0))
			throw new ArgumentException("星球水库存必须有限、非负且格序等长");
		OceanKm3 = oceanKm3;
		StandingKm3 = Array.AsReadOnly(standing);
		SoilKm3 = Array.AsReadOnly(soil);
		SkyKm3 = Array.AsReadOnly(sky);
		GroundwaterKm3 = Array.AsReadOnly(groundwater);
		TotalKm3 = oceanKm3 + soil.Sum() + sky.Sum() + groundwater.Sum() + standing.Sum();
	}
}
