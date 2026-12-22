using System;
using Godot;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>在已有山带中恢复主脊的连续走向。支脊沿次一级山脊延伸，越靠近主脊越高。</summary>
internal sealed class RidgeRelief
{
	readonly SphericalFbmNoise _spine;
	readonly SphericalFbmNoise _branches;
	readonly SphericalFbmNoise _structure;
	readonly float _modulation;

	internal RidgeRelief(int seed, TerrainSpec terrain, float spacingKm)
	{
		// 与造山阶段共用基频和种子。只取最长波的零线，避免细节噪声在平滑后把主脊分割成山包。
		_spine = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Ridge),
			terrain.MountainRidgeWavelengthKm, 1);
		_branches = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_RidgeBranch),
			HighlandOps.BranchWavelengthKm, 1);
		_structure = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_RidgeProfile),
			HighlandOps.BranchWavelengthKm, 2);
		float shortest = Math.Min(HighlandOps.BranchWavelengthKm, terrain.MountainRidgeWavelengthKm);
		// 不足三个格距的脊间距无法辨识，用户关闭山脊调制时同样不生成细节。
		_modulation = MathOps.Smoothstep(6, 16, shortest / spacingKm)
			* (1 - Math.Clamp(terrain.MountainRidgeFloor, 0, 1));
	}

	internal float OffsetM(Vector3 direction, float beltM, float elevationM)
	{
		float weight = _modulation * MathOps.Smoothstep(18, 54, beltM)
			* MathOps.Smoothstep(48, 92, elevationM) * (1 - MathOps.Smoothstep(265, 375, elevationM));
		if (weight <= 0) return 0;
		// 同一条主脊在宽肩与窄脊之间过渡。两侧坡宽不同，但主脊位置仍贴合造山骨架。
		float profile = Math.Clamp(2f * _structure.Sample(direction), -1, 1);
		float ridge = _spine.Sample(direction);
		float branch = _branches.Sample(direction);
		float axis = Math.Abs(ridge);
		float width = 0.16f + 0.065f * profile + MathF.CopySign(0.032f, ridge) * Math.Clamp(2 * branch, -1, 1);
		float spine = 1 - MathOps.Smoothstep(0, width, axis);
		float spur = 1 - MathOps.Smoothstep(0, 0.13f - 0.042f * profile, Math.Abs(branch));
		// 两脊相交时取较高者，保留脊间低谷，限制对峰顶和低地的影响。
		float crest = Math.Max(spine, spur * (0.75f - 0.45f * MathOps.Smoothstep(0, 0.42f + 0.20f * profile, axis)));
		return weight * Math.Min(66, 0.44f * elevationM) * (crest - 0.25f);
	}
}
