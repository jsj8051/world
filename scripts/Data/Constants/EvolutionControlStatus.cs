namespace World.Data;

/// <summary>文明演化会话的播放、跳转与故障状态。</summary>
public enum EvolutionControlStatus : byte
{
	Uninitialized,
	Paused,
	Playing,
	Seeking,
	Faulted,
}
