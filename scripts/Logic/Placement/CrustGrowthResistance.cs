using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>陆壳生长采用各向同性阻力，或沿弧带优先延伸。</summary>
public enum CrustGrowth { Isotropic, AxisGuided }

/// <summary>为所有陆壳省提供同一张球面生长阻力图。宿主、起点和格数预算由 PlateCrustOps 决定。</summary>
internal static class CrustGrowthResistance
{
	internal static CrustGrowth Bind(AlgorithmChoice choice)
	{
		const string step = "板块/陆壳生长";
		return choice.RequireVersionOne(step) switch
		{
			"isotropic" => CrustGrowth.Isotropic,
			"axis-guided" => CrustGrowth.AxisGuided,
			_ => throw choice.Unknown(step),
		};
	}

	internal static float[] Build(Ball ball, int seed, ContinentLayout layout, CrustGrowth growth)
	{
		float minWavelength = (float)(3 * SpatialScale.Of(ball).NeighborCenterKm);
		SphericalFbmNoise Field(int tag, float wavelengthKm) =>
			new(SeedDerivation.Derive(seed, tag), Math.Max(wavelengthKm, minWavelength), 1);

		var broad = Field(SeedDerivation.Plate_Crust, 4300);
		var regional = Field(SeedDerivation.Plate_CrustDetail, 1450);
		var axis = growth switch
		{
			CrustGrowth.Isotropic => null,
			CrustGrowth.AxisGuided => Field(SeedDerivation.Plate_CrustAxis, 3600),
			_ => throw new ArgumentOutOfRangeException(nameof(growth)),
		};
		// 盘古需保留宽阔的陆桥，群岛基线较低，过窄的陆壳会整体没入海面。
		float strength = layout switch
		{
			ContinentLayout.Pangea => .44f,
			ContinentLayout.Archipelago => .38f,
			_ => .78f,
		};
		var resistance = new float[ball.CellDirs.Length];
		BackgroundParallelism.ForEachIndex(resistance.Length, cell =>
		{
			var direction = ball.CellDirs[cell];
			float shape = .72f * broad.Sample(direction) + .28f * regional.Sample(direction);
			float cost = 4.8f * shape;
			float limit = 2f;
			if (axis != null)
			{
				// 沿独立长波场的零线优先伸展。弧带之间相对难以跨越，给海湾留出空间。
				float along = 1 - MathOps.Smoothstep(.015f, .23f, Math.Abs(axis.Sample(direction)));
				cost += strength * (2 * shape + 2.4f * (.5f - along));
				limit += strength;
			}
			resistance[cell] = MathF.Exp(Math.Clamp(cost, -limit, limit));
		});
		return resistance;
	}
}
