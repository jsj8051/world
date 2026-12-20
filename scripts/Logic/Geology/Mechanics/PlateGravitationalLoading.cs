using System;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>Normalized gravitational pressure gradients of supported crust drive internal spreading without adding a rigid plate torque.</summary>
internal static class PlateGravitationalLoading
{
	const double ReferenceViscosityPaS = 1e23;
	const double RootViscosityPaS = 1e22;
	const double GravityMPerS2 = 9.81;
	const double SecondsPerYear = 365.25 * 86400;
	internal static double[] Build(PlateMechanicalMesh mesh, PlateMechanicalPartition partition,
		SculptingSurfaceState surface, EvolutionSpec material)
	{
		var loads = new double[3 * partition.Areas.Length];
		if (surface.ContinentalCrust == null) return loads;
		var pressure = new double[partition.Areas.Length];
		double radius = SphericalFbmNoise.WorldRadiusKm, normal = material.InitialContinentalThicknessKm;
		double buoyancy = 1 - material.ContinentalDensityKgM3 / material.MantleDensityKgM3;
		// Divide thin-sheet GPE (rho*g*buoyancy*H²/2) by the viscous stress
		// scale eta*H0/dt for the depth-averaged deforming sheet.
		double pressureScale = .5 * material.ContinentalDensityKgM3 * GravityMPerS2 * buoyancy
			* (normal * 1000) * (material.StepYears * SecondsPerYear) / ReferenceViscosityPaS;
		for (int cell = 0; cell < surface.CellCount; cell++)
		{
			double anomaly = surface.ContinentalCrust[cell].ThicknessAnomalyKm(normal, mesh.Area[cell] * radius * radius);
			double thicknessRatio = 1 + anomaly / normal;
			// 只有增厚的山根逐步弱化。正常及减薄的大陆保留参考黏度，避免整片大陆过度伸展。
			double rootFraction = PlateMaterialFailure.RootWeakeningFraction(anomaly, normal);
			// 整层共同变形时按承载份额叠加黏性阻力。下地壳相对流动仍独立计算。
			double viscosity = ReferenceViscosityPaS * (1 - rootFraction) + RootViscosityPaS * rootFraction;
			double mobility = ReferenceViscosityPaS / viscosity;
			// 用节点内全部材料的平均压力，避免只采样粗节点交界处被拉薄的几排细格。
			int node = partition.NodeOfCell[cell];
			pressure[node] += pressureScale * mobility * (thicknessRatio * thicknessRatio - 1)
				* (mesh.Area[cell] / partition.Areas[node]);
		}
		RemovePlateMean(pressure, partition, surface.SampledPlateOrientations.Count);
		// 共享边压力对两节点的相对张开做功。两侧使用同一力臂、相反力矩，逐边抵消刚体转动。
		foreach (var edge in mesh.Edges)
		{
			if (surface.PlateOfCell[edge.First] != surface.PlateOfCell[edge.Second]) continue;
			int a = partition.NodeOfCell[edge.First], b = partition.NodeOfCell[edge.Second];
			if (a == b) continue;
			var midpoint = (mesh.Ball.CellDirs[edge.First] + mesh.Ball.CellDirs[edge.Second]).Normalized();
			var normalDirection = (mesh.Ball.CellDirs[edge.Second] - mesh.Ball.CellDirs[edge.First]).Normalized();
			var moment = midpoint.Cross(normalDirection);
			double traction = .5 * edge.Length * (pressure[a] + pressure[b]);
			for (int axis = 0; axis < 3; axis++)
			{
				double torque = moment[axis] * traction;
				loads[3 * a + axis] -= torque;
				loads[3 * b + axis] += torque;
			}
		}
		return loads;
	}

	// 各板以自身平均压力为参考，等厚板在自由边界也不产生伸缩。
	static void RemovePlateMean(double[] pressure, PlateMechanicalPartition partition, int plateCount)
	{
		var total = new double[plateCount];
		var area = new double[total.Length];
		for (int node = 0; node < partition.Areas.Length; node++)
		{
			int plate = partition.Plates[node];
			total[plate] += pressure[node] * partition.Areas[node];
			area[plate] += partition.Areas[node];
		}
		for (int node = 0; node < partition.Areas.Length; node++)
		{
			int plate = partition.Plates[node];
			pressure[node] -= total[plate] / area[plate];
		}
	}
}
