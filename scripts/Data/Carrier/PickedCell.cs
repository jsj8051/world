namespace World.Data;

/// <summary>
/// 一次拾取的纯数据结果（坐标 / 海拔 / 海陆 / 各距离）：点选那一刻的自足快照。
/// 属 <c>Data/Carrier/</c>：查询链内部流通的数据形状（查询方写、界面读），不是 <c>Data/Spec/</c> 那种外部旋钮。
/// struct 而非 class：无身份的只读快照，值语义、拷贝便宜、可按 <c>in</c> 传参。
/// </summary>
public struct PickedCell
{
	public ulong CellId;
	public int Index;
	public float LatDeg, LngDeg, ElevM;
	public bool IsLand;
	public float LandFraction;
	public int LandmassId;
	public int DistToCoast, DistToLand;
	public BiomeType? Biome;
}
