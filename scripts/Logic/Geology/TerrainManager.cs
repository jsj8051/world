using System;
using System.Threading.Tasks;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>生成初始地表并从当前海拔派生陆海事实。板块运动和侵蚀由演化模块处理。</summary>
public sealed class TerrainManager
{
	/// <summary>逐格最终海拔（米；已乘 <see cref="TerrainSpec.VerticalScale"/>；渲染 / 信息卡 / 下游阶段的唯一来源）。</summary>
	public float[] HeightM { get; private set; } = Array.Empty<float>();

	/// <summary>最终陆海掩码（世界事实；与渲染高度逐格一致）。</summary>
	public bool[] FinalLand { get; private set; } = Array.Empty<bool>();
	/// <summary>陆占比 ∈[0,1]（格 + 6 邻居 FinalLand 占比；连续辅助数据）。</summary>
	public float[] FinalLandFraction { get; private set; } = Array.Empty<float>();
	/// <summary>陆块归属（FinalLand 连通分量；海格 = −1）。</summary>
	public int[] FinalLandmassId { get; private set; } = Array.Empty<int>();
	public int FinalLandmassCount { get; private set; }
	/// <summary>陆格离海跳数（海格 = 0）。</summary>
	public int[] FinalDistToCoast { get; private set; } = Array.Empty<int>();
	/// <summary>海格离岸跳数（陆格 = 0）。</summary>
	public int[] FinalDistToLand { get; private set; } = Array.Empty<int>();

	/// <summary>本阶段的构造影响场（地形与地壳图共用同一份）。</summary>
	public TectonicInfluenceSet Tectonic { get; private set; } = null;

	/// <summary>第 0 轮只铺陆面、岸坡和初始洋底。板块边界和相对运动不参与定高。</summary>
	internal static float[] BuildInitialHeight(Ball ball, WorldSpec spec, CrustField crust, float landBaseDropM)
		=> BuildBaseSurface(ball, spec, crust, landBaseDropM).HeightM;

	/// <summary>陆面和洋底合成后保留原始陆壳及内陆程度，用于静态地形的高原选址。</summary>
	internal static (float[] HeightM, bool[] Continental, float[] Inland) BuildBaseSurface(
		Ball ball, WorldSpec spec, CrustField crust, float landBaseDropM)
	{
		TerrainSpec terrain = spec.Terrain;
		EvolutionSpec evolution = spec.Evolution;
		evolution.Validate();
		float scale = HeightScale(terrain);
		float seaM = terrain.SeaLevelM / scale;
		var continental = ContinentalMask(crust);
		var margin = ContinentalMargin.Build(ball, spec.Seed, terrain, continental);
		var land = LandFieldOps.Build(ball, spec.Seed, terrain, continental,
			terrain.LandBaseM - landBaseDropM, margin, seaM);
		if (ContinentLayouts.Resolve(spec) == ContinentLayout.Earthlike)
			ContinentalReliefAmplitude.Limit(ball, terrain, continental, land);
		var height = land.HeightM;
		var aboveSea = new bool[height.Length];
		Parallel.For(0, height.Length, i =>
		{
			if (!continental[i]) return;
			if (margin != null) height[i] = margin.JoinLand(i, height[i]);
			aboveSea[i] = height[i] > seaM;
		});

		// 初始洋龄已经计入洋底基准，之后每轮只计算新增的冷却沉降。
		double initialAge = Math.Min(evolution.InitialOceanAgeMa, evolution.MaxCoolingAgeMa);
		float abyssDepth = (float)((evolution.NewOceanElevationM
			- evolution.CoolingDepthMPerSqrtMa * Math.Sqrt(initialAge)) / scale);
		var ocean = OceanDepthOps.BuildBase(ball, spec.Seed, terrain, continental, aboveSea, abyssDepth, margin);
		for (int i = 0; i < height.Length; i++)
			height[i] = (continental[i] ? height[i] : ocean.DepthM[i]) * scale;
		InitialInlandSeaOps.Fill(ball, height, crust.Type, terrain.SeaLevelM);
		return (height, continental, land.Inland);
	}

	static bool[] ContinentalMask(CrustField crust)
	{
		var continental = new bool[crust.Type.Length];
		for (int i = 0; i < continental.Length; i++)
			continental[i] = crust.Type[i] == CrustType.Continental;
		return continental;
	}

	internal static float HeightScale(TerrainSpec spec) => spec.VerticalScale > 0f ? spec.VerticalScale : 1f;

	/// <summary>
	/// 用已保存的最终事实装配地形（导入地图用）。只校验，不派生距离或陆块。
	/// </summary>
	internal void LoadSaved(float[] heightM, bool[] finalLand, float[] finalLandFraction,
		int[] finalLandmassId, int finalLandmassCount, int[] finalDistToCoast, int[] finalDistToLand,
		TectonicInfluenceSet tectonic)
	{
		if (heightM == null) throw new ArgumentNullException(nameof(heightM));
		int n = heightM.Length;
		if (finalLand == null || finalLand.Length != n
			|| finalLandFraction == null || finalLandFraction.Length != n
			|| finalLandmassId == null || finalLandmassId.Length != n
			|| finalDistToCoast == null || finalDistToCoast.Length != n
			|| finalDistToLand == null || finalDistToLand.Length != n)
			throw new ArgumentException("导入地形的逐格数组长度不一致");
		HeightM = heightM;
		FinalLand = finalLand;
		FinalLandFraction = finalLandFraction;
		FinalLandmassId = finalLandmassId;
		FinalLandmassCount = finalLandmassCount;
		FinalDistToCoast = finalDistToCoast;
		FinalDistToLand = finalDistToLand;
		Tectonic = tectonic;
	}

	internal void SetSurface(Ball ball, float[] height, float seaLevelM, TectonicInfluenceSet tectonic)
	{
		TerrainFactsOps.Field facts = TerrainFactsOps.Build(ball, height, seaLevelM);
		HeightM = height;
		Tectonic = tectonic;
		FinalLand = facts.Land;
		FinalLandFraction = facts.LandFraction;
		FinalLandmassId = facts.LandmassId;
		FinalLandmassCount = facts.LandmassCount;
		FinalDistToCoast = facts.DistToCoast;
		FinalDistToLand = facts.DistToLand;
	}
}
