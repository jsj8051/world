using System;
using System.Linq;
using Godot;                 // 仅 Vector3 结构体（纯值类型）；测试宿主可用
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 陆壳高地的构造算子：给陆壳格算 <c>MountainM</c>（山带 + 老山 + 丘陵）与 <c>PlateauM</c>
/// （高原底座）两样加性高度；洋壳格不参与，海底由 <see cref="OceanDepthOps"/> 定。
/// 山带按 <see cref="BoundaryRole"/> 分档（陆×陆两侧宽带高山、陆×洋陆侧退后窄链、俯冲侧低矮增生楔）；
/// 陆×陆带宽随汇聚强度加宽、张裂带压低抬升；走向弯曲与 <see cref="SphericalFbmNoise.SampleRidged"/>
/// 山脊骨架只改形状，不改峰高目标。
/// 幅度走归一制：相对抬升的 P99.7 映射到 <see cref="TerrainSpec.MountainPeakM"/>，归一在平滑之后做，
/// 故削毛刺不改峰高目标。高原底座是独立一层且沿海岸收掉，末步交 <see cref="ErosionOps"/> 细化 + 虚拟侵蚀。
/// 本类只产构造高度，陆面噪声基底与“多深入大陆”的大尺度值由 <see cref="LandFieldOps"/> 给。
/// </summary>
internal static class HighlandOps
{
	// 噪声尺度（形状常量）：物理旋钮进 TerrainSpec，纹理尺度留在这里（与 OceanDepthOps 同分工）。
	const float OldWavelengthKm = 8091f;
	const int OldOctaves = 5;
	const float HillsWavelengthKm = 6962f;
	const int HillsOctaves = 4;
	const float ReachWavelengthKm = 13981f;
	const int ReachOctaves = 4;
	const float AlongWavelengthKm = 6699f;
	const int AlongOctaves = 4;
	const float ShieldWavelengthKm = 12776f;
	const int ShieldOctaves = 4;
	const float BeltWarpWavelengthKm = 2070f;
	const int BeltWarpOctaves = 2;
	internal const float BranchWavelengthKm = 847f;
	const int BranchOctaves = 2;

	// 「冒头门」的分位（只在陆壳格上取）：低分位开始出现、高分位完全出现。
	// 用分位而非固定阈值 ⇒ 与噪声值域无关；覆盖率 ≈ 1 − 低分位（老山 ≈10%，丘陵 ≈30%）。
	const double OldQtyLow = 0.90;
	const double OldQtyHigh = 0.99;
	const double HillsQtyLow = 0.70;
	const double HillsQtyHigh = 0.97;
	const double AlongQtyLow = 0.55;
	const double AlongQtyHigh = 0.85;
	const double ShieldQtyLow = 0.77;
	const double ShieldQtyHigh = 0.94;

	/// <summary>分位抽样的样本上限（格集超过它就按步长抽样；只用于定阈值，不必全量排序）。</summary>
	const int QuantileSampleCap = 262144;

	/// <summary>结果。<c>MountainM</c>：山带 + 老山 + 丘陵 + 裂谷肩（≥ 0）；<c>PlateauM</c>：高原底座（≥ 0）；
	/// <c>SubsidenceM</c>：裂谷轴部沉降（≥ 0，侵蚀后单独扣除）。三场只在陆壳格上有意义。</summary>
	internal readonly record struct Field(float[] MountainM, float[] PlateauM, float[] SubsidenceM);

	/// <summary>构建陆壳高地场；洋壳格不参与。</summary>
	/// <param name="tectonic">逐通道构造影响场（与地图同一份）。</param>
	internal static Field Build(Ball ball, int seed, TerrainSpec spec, bool[] continental,
		float[] height, float[] inland, PlateFacts plate, TectonicInfluenceSet tectonic)
	{
		int n = ball.CellDirs.Length;
		var cells = Enumerable.Range(0, n).Where(i => continental[i]).ToArray();
		var samples = new QuantileSample(cells.Length);
		float scale = ElevationScale.From(spec);
		float seaM = spec.SeaLevelM / scale;
		double spacing = SpatialScale.Of(ball).NeighborCenterKm;
		var rift = tectonic.Get(TectonicChannel.ContinentalRift);
		TectonicInfluenceField[] convergence =
		[
			tectonic.Get(TectonicChannel.ContinentalCollision),
			tectonic.Get(TectonicChannel.ContinentalArc),
			tectonic.Get(TectonicChannel.Subduction),
		];

		var ridge = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_Ridge), spec.MountainRidgeWavelengthKm,
			NoiseSampling.ClampRidgedOctaves(spec.MountainRidgeOctaves, spec.MountainRidgeWavelengthKm,
				spacing));
		var branch = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_RidgeBranch), BranchWavelengthKm,
			NoiseSampling.ClampRidgedOctaves(BranchOctaves, BranchWavelengthKm,
				spacing));
		var oldRange = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_OldRange), OldWavelengthKm, OldOctaves);
		var hills = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_Hills), HillsWavelengthKm, HillsOctaves);
		var reach = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_Reach), ReachWavelengthKm, ReachOctaves);
		var along = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_Along), AlongWavelengthKm, AlongOctaves);
		var shield = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_Shield), ShieldWavelengthKm, ShieldOctaves);
		var beltWarp = new SphericalFbmNoise(
			SeedDerivation.Derive(seed, SeedDerivation.Terrain_BeltWarp), BeltWarpWavelengthKm,
			NoiseSampling.ClampOctaves(BeltWarpOctaves, BeltWarpWavelengthKm,
				3.0 * spacing));

		// 采样和分位仅涉及陆壳，局部下标 k 始终按格号升序排列。
		var oldRaw = new float[cells.Length];
		var hillsRaw = new float[cells.Length];
		var alongRaw = new float[cells.Length];
		var shieldRaw = new float[cells.Length];
		BackgroundParallelism.ForEachIndex(cells.Length, k =>
		{
			int cell = cells[k];
			var dir = ball.CellDirs[cell];
			oldRaw[k] = oldRange.SampleRidged(dir);
			hillsRaw[k] = hills.Sample(dir);
			alongRaw[k] = along.Sample(dir);
			shieldRaw[k] = inland[cell] + shield.Sample(dir);
		});
		var oldQ = Range(oldRaw, OldQtyLow, OldQtyHigh);
		var hillsQ = Range(hillsRaw, HillsQtyLow, HillsQtyHigh);
		var alongQ = Range(alongRaw, AlongQtyLow, AlongQtyHigh);
		// 盾状台地的抬升阈值只看海平面以上的陆壳。
		var exposed = Enumerable.Range(0, cells.Length).Where(k => height[cells[k]] / scale > seaM).ToArray();
		samples.Collect(shieldRaw, exposed, limit: QuantileSampleCap);
		var shieldQ = samples.Range(ShieldQtyLow, ShieldQtyHigh);

		var uplift = new float[n];
		var plateau = new float[n];
		float warpKm = Math.Clamp(spec.MountainBeltWarpKm, 0f, 282f);
		BackgroundParallelism.ForEachIndex(cells.Length, k =>
		{
			int cell = cells[k];
			var dir = ball.CellDirs[cell];
			var (role, distance, strength) = NearestConvergence(cell, convergence, plate);
			if (role is not (BoundaryRole.None or BoundaryRole.Slab))
				distance = MathF.Max(0f, distance + warpKm * beltWarp.Sample(dir));
			if (strength > 0f)
				uplift[cell] = BeltHeightM(spec, role, distance, strength, ridge.SampleRidged(dir), branch.SampleRidged(dir));

			float platform = 0f;
			if (role is BoundaryRole.Upper or BoundaryRole.Arc && strength > spec.PlateauConvMin)
			{
				float alongWeight = MathOps.Smoothstep(alongQ.Low, alongQ.High, alongRaw[k]);
				platform = PlateauHeightM(spec, role, distance, strength, reach.Sample(dir)) * alongWeight;
			}
			platform += spec.PlateauShieldHeightM * MathOps.Smoothstep(shieldQ.Low, shieldQ.High, shieldRaw[k]);
			plateau[cell] = platform * MathOps.Smoothstep(0f, spec.PlateauCoastFadeM, height[cell] / scale - seaM);
		});

		// 先平滑再按 P99.7 归一，削去毛刺后仍保持目标峰高。
		// 只写陆壳，洋壳仍为零，避免平滑越过壳型边界后改变侵蚀入口的坡度。
		var relief = new float[n];
		BackgroundParallelism.ForEachIndex(cells.Length, k =>
		{
			int cell = cells[k];
			relief[cell] = FieldBlurOps.Blend(uplift, cell, ball.CellNeighbors[cell], spec.MountainSmoothWeight);
		});
		samples.Collect(relief, cells, positiveOnly: true, limit: QuantileSampleCap);
		float reference = samples.At(0.997);
		float gain = reference > 0f ? spec.MountainPeakM / reference : 0f;
		var subsidence = new float[n];
		BackgroundParallelism.ForEachIndex(cells.Length, k =>
		{
			int cell = cells[k];
			float oldWeight = MathOps.Smoothstep(oldQ.Low, oldQ.High, oldRaw[k])
				* MathOps.Smoothstep(hillsQ.Low, hillsQ.High, hillsRaw[k] + 0.3f);
			float hillWeight = MathOps.Smoothstep(hillsQ.Low, hillsQ.High, hillsRaw[k]);
			float background = spec.OldMountainHeightM * oldWeight + spec.HillsHeightM * hillWeight;
			relief[cell] = relief[cell] * gain + background;
			if (rift.SourceIndex.Length == 0 || rift.SourceIndex[cell] < 0) return;

			float distance = rift.DistanceKm[cell];
			float strength = TectonicSourceOps.StrengthAt(rift, cell, plate.Boundary.EdgeMotion);
			float band = MathOps.GaussianBand(distance, 0f, spec.RiftBandKm);
			float core = MathOps.GaussianBand(distance, 0f, spec.RiftBandKm * 0.55f);
			float shoulder = MathOps.GaussianBand(distance, spec.RiftBandKm, spec.RiftBandKm * 0.6f);
			float suppress = 1f - spec.RiftSuppressStrength * strength * band;
			relief[cell] = relief[cell] * suppress + spec.RiftShoulderHeightM * strength * shoulder;
			subsidence[cell] = spec.RiftDepthM * strength * core;
		});

		var mountain = ErosionOps.Build(ball, seed, spec, continental, relief);
		FieldBlurOps.Blur(ball, plateau, FieldBlurOps.NeighborMeanWeight, spec.PlateauSmoothPasses);
		return new Field(mountain, plateau, subsidence);

		(float Low, float High) Range(float[] field, double low, double high)
		{
			samples.Collect(field, QuantileSampleCap);
			return samples.Range(low, high);
		}
	}

	// 等距时优先陆陆碰撞，再取陆缘弧和俯冲带。仅在找到最近通道后才读取边界角色。
	static (BoundaryRole Role, float DistanceKm, float Strength) NearestConvergence(int cell,
		TectonicInfluenceField[] fields, PlateFacts plate)
	{
		TectonicInfluenceField nearest = null;
		float distance = float.MaxValue;
		foreach (var field in fields)
		{
			if (field.SourceIndex.Length == 0 || field.SourceIndex[cell] < 0 || field.DistanceKm[cell] >= distance) continue;
			nearest = field;
			distance = field.DistanceKm[cell];
		}
		if (nearest == null) return (BoundaryRole.None, 0f, 0f);
		var source = nearest.Sources[nearest.SourceIndex[cell]];
		int edge = source.EdgeIndex;
		var side = source.SideCell == plate.Boundaries.Edges[edge].CellA
			? plate.Boundary.EdgeRoleA[edge] : plate.Boundary.EdgeRoleB[edge];
		var role = nearest.Channel switch
		{
			TectonicChannel.ContinentalArc => BoundaryRole.Arc,
			TectonicChannel.Subduction => BoundaryRole.Slab,
			_ => side == BoundarySideRole.Underthrusting ? BoundaryRole.Lower : BoundaryRole.Upper,
		};
		return (role, distance, TectonicSourceOps.StrengthAt(nearest, cell, plate.Boundary.EdgeMotion));
	}

	static float BeltHeightM(TerrainSpec spec, BoundaryRole role, float distance, float strength,
		float ridge, float branch)
	{
		float collisionWidth = spec.MountainUpperBandKm + spec.MountainBandConvSpreadKm * strength;
		var (coefficient, width, center) = role switch
		{
			BoundaryRole.Lower => (spec.MountainLowerCoef, collisionWidth, 0f),
			BoundaryRole.Arc => (spec.MountainArcCoef, spec.MountainArcBandKm, spec.MountainArcInlandKm),
			BoundaryRole.Slab => (spec.MountainSlabCoef, spec.MountainSlabBandKm, 0f),
			_ => (spec.MountainUpperCoef, collisionWidth, 0f),
		};
		float asymmetry = Math.Clamp(spec.MountainAsymmetry, 0f, 0.45f);
		float skewPower = 1.6f - 0.4f * (asymmetry / 0.45f);
		float floor = Math.Clamp(spec.MountainRidgeFloor, 0f, 1f);
		float sharpness = Math.Clamp(spec.MountainRidgeSharpness, 1f, 3f);
		width *= 0.85f + 0.30f * branch;
		float modulation = floor + (1f - floor) * MathF.Pow(ridge, sharpness) * (0.60f + 0.40f * branch);
		return coefficient * spec.MountainPeakM * strength
			* BandProfile(distance, center, width, asymmetry, skewPower) * modulation;
	}

	static float PlateauHeightM(TerrainSpec spec, BoundaryRole role, float distance, float strength, float reachNoise)
	{
		float reach = (role == BoundaryRole.Upper ? spec.PlateauUpperReachKm : spec.PlateauArcReachKm)
			+ spec.PlateauReachSpreadKm * (0.5f + 0.5f * reachNoise);
		float band = MathOps.Smoothstep(0f, spec.PlateauInnerRampKm, distance)
			* (1f - MathOps.Smoothstep(reach, reach + spec.PlateauOuterRampKm, distance));
		return (role == BoundaryRole.Upper ? spec.PlateauUpperHeightM : spec.PlateauArcHeightM)
			* MathOps.Smoothstep(spec.PlateauConvMin, spec.PlateauConvFull, strength) * band;
	}

	/// <summary>山带剖面。<paramref name="center"/> &gt; 0（陆×洋山链）⇒ 双侧不同宽：海侧 <c>w(1−a)</c> 陡、
	/// 陆侧 <c>w(1+a)</c> 缓；<paramref name="center"/> = 0（陆×陆 / 增生楔，d 只有正值）⇒ 单侧偏斜
	/// <c>exp(−(d/w')^p)</c>，<paramref name="skewPower"/> ∈ [1.2,1.6] ⇒ 边界侧陡、向内陆拖长。</summary>
	static float BandProfile(float d, float center, float w, float asymmetry, float skewPower)
	{
		if (!(w > 0f)) return 0f;
		if (center > 0f)
		{
			float sideWidth = d < center ? w * (1f - asymmetry) : w * (1f + asymmetry);
			return MathOps.GaussianBand(d, center, sideWidth);
		}
		float width = w * (1f + asymmetry);
		if (!(width > 0f)) return 0f;
		float t = d / width;
		if (t > 4f) return 0f;
		return MathF.Exp(-MathF.Pow(t, skewPower));
	}

}
