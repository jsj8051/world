using System;
using System.Threading.Tasks;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>将高原底座、山系和区域起伏合成到既有陆地。海底与海岸轮廓保持不变。</summary>
internal static class ContinentalReliefComposer
{
	// 高度常量为基准米，水平距离为 km。远离海岸后才允许完整抬升。
	const float CoastalTransitionKm = 160f;
	const float FoothillWavelengthKm = 320f;
	const float RuggednessWavelengthKm = 1450f;
	const float PeakScaleM = 410f;

	internal static float[] Build(Ball ball, int seed, float[] heightM, bool[] continental,
		HighlandOps.Field highlands, float seaLevelM, float scale)
	{
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		float wavelength = Math.Max(FoothillWavelengthKm, 3f * spacing);
		var detail = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Foothills),
			wavelength, NoiseSampling.ClampOctaves(2, wavelength, 3f * spacing));
		var ruggedness = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Ruggedness),
			Math.Max(RuggednessWavelengthKm, 3f * spacing), 1);
		// 边界最近来源切换时会留下窄条纹。仅平滑山体抬升，保留基底与后续的脊谷细节。
		var mountains = (float[])highlands.MountainM.Clone();
		FieldBlurOps.Blur(ball, mountains, 0.75f, 2);
		var coast = LandMaskOps.HopsFrom(ball, i => heightM[i] <= seaLevelM);
		var result = (float[])heightM.Clone();
		Parallel.For(0, result.Length, i =>
		{
			if (!continental[i] || heightM[i] <= seaLevelM) return;
			float elevation = (heightM[i] - seaLevelM) / scale;
			float inland = coast[i] < 0 ? 1f : MathOps.Smoothstep(0f, CoastalTransitionKm, (coast[i] - 0.5f) * spacing);
			var direction = ball.CellDirs[i];
			float shaped = ShapeInterior(elevation, mountains[i], highlands.PlateauM[i],
				highlands.SubsidenceM[i], detail.Sample(direction), ruggedness.Sample(direction));
			float aboveSea = elevation + inland * (shaped - elevation);
			result[i] = Math.Max(MathF.BitIncrement(seaLevelM), seaLevelM + scale * aboveSea);
		});
		DrainIsolatedHollows(ball, heightM, result, seaLevelM);
		return result;
	}

	static float ShapeInterior(float elevation, float mountain, float plateau, float subsidence,
		float detail, float ruggedness)
	{
		// 山前弱抬升逐渐收窄。高原与主脊重叠处只保留部分底座，避免两次完整抬升。
		float ridge = mountain * (0.43f + 0.35f * MathOps.Smoothstep(0f, 105f, mountain));
		float platform = plateau * (0.67f - 0.36f * MathOps.Smoothstep(0f, 130f, mountain));
		// 大陆基底本身已有长波隆起。越过丘陵带后逐步减弱这一项，避免内陆普遍变成高原。
		float baseRelief = 0.95f * elevation - 0.45f * Math.Max(0f, elevation - 26f);
		float raised = baseRelief + platform + ridge;
		float regional = raised - Math.Min(0.65f * raised, subsidence);
		// 保留低平原的连续性，高原中心比同海拔的山地更平坦。
		float roughness = MathOps.Smoothstep(4f, 20f, elevation + ridge);
		float variation = 1f + 0.65f * Math.Clamp(2f * ruggedness, -1f, 1f);
		float amplitude = Math.Min(1.7f * regional, variation * (5f + 38f * roughness) + 0.2f * ridge);
		// 深谷逐渐趋近海面，避免统一截断形成整片等高的谷底。
		float local = regional + amplitude * detail;
		if (local < 0.5f * regional) local = 0.25f * regional * regional / (regional - local);
		return PeakScaleM * MathF.Tanh(local / PeakScaleM);
	}

	// 只处理新出现且跨一格就能排出的孤坑。保留初始盆地及有连续洼地的谷底。
	static void DrainIsolatedHollows(Ball ball, float[] original, float[] height, float sea)
	{
		var before = (float[])height.Clone();
		for (int i = 0; i < height.Length; i++)
		{
			if (before[i] <= sea || before[i] == original[i]) continue;
			int outlet = i;
			bool hadDescent = false;
			foreach (int j in ball.CellNeighbors[i])
			{
				hadDescent |= original[j] < original[i];
				if (outlet == i || before[j] < before[outlet]) outlet = j;
			}
			if (!hadDescent || before[outlet] <= before[i]) continue;
			foreach (int j in ball.CellNeighbors[outlet])
				if (j != i && before[j] < before[outlet])
				{
					height[i] = MathF.BitIncrement(before[outlet]);
					break;
				}
		}
	}
}
