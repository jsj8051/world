using World.Application.Loading;

namespace World.Application.Generation;

/// <summary>
/// 地理地图在 res4 一次生成。生产策略属于应用层而非生成参数类型，
/// 且不依附场景节点，故与运行时宿主 <c>World.Runtime</c> 分开。
/// </summary>
internal static class WorldGenerationPresets
{
	/// <summary>世界生产分辨率 = res4：res4 是世界本身的空间离散尺度
	/// （288,122 格、每格 1,770 km²、格边长 ≈26.1 km），各模拟系统都应适配这个尺度。
	/// 不得靠降低生产分辨率规避子系统的尺度适配缺陷；res1~res4 是诊断实验档，不是从中挑生产档。
	/// </summary>
	internal const int ProductionRes = 4;

	internal static readonly WorldGenerationOptions Production = new(ProductionRes);
}
