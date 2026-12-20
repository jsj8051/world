namespace World.Data;

/// <summary>汇聚边的进一步分类；<see cref="None"/> 覆盖张裂、走滑与不活动。</summary>
public enum ConvergenceKind : byte
{
	None,
	Collision,
	Subduction,
}
