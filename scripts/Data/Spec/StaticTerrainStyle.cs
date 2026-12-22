namespace World.Data;

/// <summary>静态世界如何使用初始陆海轮廓。</summary>
public enum StaticTerrainStyle
{
	/// <summary>保留海陆基底的海岸与海底。</summary>
	FixedCoast,
	/// <summary>引导陆壳沿弧带延伸，生成海湾、岬角和陆架岛链，按区域组织山系与汇水坡面。</summary>
	Regional,
}
