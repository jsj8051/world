namespace World.Logic;

/// <summary>
/// 单一种子派生表：主种子 × 用途标签 ⇒ 各子系统独立随机流，避免散落的魔数撞车。
/// 派生 = <c>seed ^ tag</c>。新增子系统 ⇒ 在表尾加一个值不与既有项重复的常量。
/// </summary>
public static class SeedDerivation
{
	// PlatePartition（板块：均匀随机种子 + 球面 Voronoi）
	/// <summary>板块种子点撒布流（`PlateSeedOps.Build`；每点消费 3 次抽样：θ / φ / 随机速率）。</summary>
	public const int Plate_Seeds = 0x914E;
	/// <summary>板块边界扰动噪声母流（`PlateFloodOps.Grow` 的 fBm 阻力场）。</summary>
	public const int Plate_Distort = 0x914F;
	/// <summary>逐格壳型流（`PlateCrustOps.Build` 的宿主板块挑选抖动）。</summary>
	public const int Plate_Crust = 0x9150;
	/// <summary>板块密度流（`PlateSeedOps.Build`；每块消费 1 次抽样）。</summary>
	public const int Plate_Density = 0x9151;
	/// <summary>陆壳生长阻力的区域细节。</summary>
	public const int Plate_CrustDetail = 0x9153;
	/// <summary>陆壳沿球面延伸的弧带。</summary>
	public const int Plate_CrustAxis = 0x9154;

	// ContinentLayouts（陆块布局档的抽取）
	/// <summary>世界形态档（地球样 / 盘古 / 群岛 / 多大陆）——每世界消费 1 次抽样。</summary>
	public const int World_Layout = 0x9152;

	// BaseSurface（陆面：高度合成的三档变化场）
	/// <summary>大尺度基线噪声（10,349 km；海陆分异的主导项）。</summary>
	public const int Terrain_Large = 0x1A6E;
	/// <summary>中尺度噪声（602 km）。</summary>
	public const int Terrain_Medium = 0x4E02;
	/// <summary>细节噪声（320 km）。</summary>
	public const int Terrain_Detail = 0x4E01;

	// HighlandOps（高地：山脊调制 / 老山 / 丘陵 / 高原 / 盾状台地）
	/// <summary>山脊骨架噪声（ridged：山脊 / 山口 / 断段）。</summary>
	public const int Terrain_Ridge = 0x7A11;
	/// <summary>次级山脊 / 分支噪声（ridged，更短波长）。</summary>
	public const int Terrain_RidgeBranch = 0x7A1F;
	/// <summary>古老山系的山脊噪声（ridged）。</summary>
	public const int Terrain_OldRange = 0x7A12;
	/// <summary>丘陵场（兼作老山系的"这一带本来就有起伏"门）。</summary>
	public const int Terrain_Hills = 0x7A13;
	/// <summary>高原内伸距离沿走向的抖动。</summary>
	public const int Terrain_Reach = 0x7A14;
	/// <summary>高原沿走向"时有时无"的调制。</summary>
	public const int Terrain_Along = 0x7A15;
	/// <summary>大陆内部零星盾状台地。</summary>
	public const int Terrain_Shield = 0x7A16;

	// ErosionOps（山体细化与虚拟侵蚀）
	/// <summary>山体的分形细化噪声（普通 fBm，叠在构造抬升上）。</summary>
	public const int Terrain_MountainDetail = 0x7A17;

	// DomainWarpOps（陆面 / 海岸 / 山带的域扭曲：三个分量各一条独立流）
	/// <summary>陆面大尺度扭曲的 X 分量。</summary>
	public const int Terrain_LandWarpX = 0x7A18;
	/// <summary>陆面大尺度扭曲的 Y 分量。</summary>
	public const int Terrain_LandWarpY = 0x7A19;
	/// <summary>陆面大尺度扭曲的 Z 分量。</summary>
	public const int Terrain_LandWarpZ = 0x7A1A;
	/// <summary>近岸扭曲的 X 分量。</summary>
	public const int Terrain_CoastWarpX = 0x7A1B;
	/// <summary>近岸扭曲的 Y 分量。</summary>
	public const int Terrain_CoastWarpY = 0x7A1C;
	/// <summary>近岸扭曲的 Z 分量。</summary>
	public const int Terrain_CoastWarpZ = 0x7A1D;
	/// <summary>山带距离场的横向弯曲（标量场，非三分量）。</summary>
	public const int Terrain_BeltWarp = 0x7A1E;
	/// <summary>大陆边缘较大尺度的湾岬起伏。</summary>
	public const int Terrain_ContinentalMargin = 0x7A20;
	/// <summary>大陆边缘较小尺度的湾岬起伏。</summary>
	public const int Terrain_ContinentalMarginDetail = 0x7A21;
	public const int Terrain_Headlands = 0x7A24;
	/// <summary>大陆边缘连片的海湾和半岛。</summary>
	public const int Terrain_Peninsulas = 0x7A25;
	/// <summary>主脊两侧坡宽和支脊延伸范围的区域变化。</summary>
	public const int Terrain_RidgeProfile = 0x7A26;
	/// <summary>陆架外缘的岛链走向和分段。</summary>
	public const int Terrain_IslandBelt = 0x7A27;
	public const int Terrain_IslandPeaks = 0x7A28;
	public const int Terrain_IslandOffset = 0x7A29;

	// 海盆基准面上的深海丘陵
	/// <summary>深海丘陵·大尺度起伏。</summary>
	public const int Ocean_Sea = 0x2B10;
	/// <summary>深海丘陵·细尺度起伏。</summary>
	public const int Ocean_SeaFine = 0x2B11;
	public const int Climate_Regional = 0x4D5E6F;
	/// <summary>派生：主种子 × 用途标签 ⇒ 子系统独立流。
	/// 恒等退化解：`Derive(seed, 0) == seed`（未列出的子系统 = 直接用主种子）。</summary>
	public static int Derive(int seed, int tag) => seed ^ tag;
}
