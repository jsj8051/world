using World.Data;

namespace World.Application.World;

/// <summary>
/// 地理演化命令和状态查询。由世界会话实现，交互端和无画面运行端都可使用。
/// </summary>
internal interface IGeographyEvolutionControl
{
	EvolutionControlStatus Status { get; }
	bool Busy { get; }
	void Play();
	void Pause();
	void Step();
	void ConfirmFault();
	/// <summary>返回不能开始跳转的原因；开始跳转时返回 null。</summary>
	string Seek(long targetRound);
	void SetSpeed(double roundsPerSecond);
}
