namespace World.Data;

/// <summary>一次世界生成的输入。各阶段配置在复制时独立，编辑新世界不会改动默认档。</summary>
public sealed class WorldSpec
{
	/// <summary>世界种子。出厂值 42。</summary>
	public int Seed { get; set; } = 42;

	/// <summary>陆块布局档：<see cref="ContinentLayout.Auto"/> = 按下面四档权重用种子抽一档（出厂值 Auto，也是默认），
	/// 指定具体档则强制该档（调试单形态用）。它决定哪些板块当陆壳、怎么排，即大陆连片还是分散。</summary>
	public ContinentLayout Layout { get; set; } = ContinentLayout.Auto;

	/// <summary>地球样的权重（几块分开的大陆，中间夹大洋）。出厂值 0.5。</summary>
	public float EarthlikeWeight { get; set; } = 0.5f;

	/// <summary>盘古样的权重（一整块超级大陆，陆壳彼此相邻）。出厂值 0.2。</summary>
	public float PangeaWeight { get; set; } = 0.2f;

	/// <summary>群岛样的权重（陆壳块最多 + 陆面基线压低 ⇒ 浅海与成串岛）。出厂值 0.1。</summary>
	public float ArchipelagoWeight { get; set; } = 0.1f;

	/// <summary>多大陆样的权重（比地球档更多块、分得更均匀）。出厂值 0.2。</summary>
	public float ManyContinentsWeight { get; set; } = 0.2f;

	/// <summary>各步骤的独立覆盖项。记录不可变，编辑草稿时整体替换。</summary>
	public WorldAlgorithms Algorithms { get; set; } = new();

	/// <summary>板块阶段配置。</summary>
	public PlateSpec Plate { get; init; } = new();

	/// <summary>地形阶段配置。</summary>
	public TerrainSpec Terrain { get; init; } = new();

	/// <summary>气候阶段配置。</summary>
	public ClimateSpec Climate { get; init; } = new();

	/// <summary>海盆基准配置。参数档缺 <c>OceanFloor</c> 段时沿用出厂值。</summary>
	public OceanFloorSpec OceanFloor { get; init; } = new();

	public WorldSpec Copy() => new()
	{
		Algorithms = Algorithms ?? throw new System.ArgumentException("世界生成缺少算法选择配置"),
		Seed = Seed,
		Layout = Layout,
		EarthlikeWeight = EarthlikeWeight,
		PangeaWeight = PangeaWeight,
		ArchipelagoWeight = ArchipelagoWeight,
		ManyContinentsWeight = ManyContinentsWeight,
		Plate = Plate?.Copy(),
		Terrain = Terrain?.Copy(),
		Climate = Climate?.Copy(),
		OceanFloor = OceanFloor?.Copy(),
	};
}
