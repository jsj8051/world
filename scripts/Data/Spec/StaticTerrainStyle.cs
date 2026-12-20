namespace World.Data;

/// <summary>静态世界如何使用初始陆海轮廓。演化会话不读取此选项。</summary>
public enum StaticTerrainStyle
{
	/// <summary>与同种子的演化初始地图共享海岸与海底。</summary>
	FixedCoast,
	/// <summary>在大陆边缘塑造海湾和岬角，按区域组织山系与汇水坡面。</summary>
	Regional,
}
