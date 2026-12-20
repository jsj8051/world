namespace World.Application.Civilization;

/// <summary>按提交顺序执行。命令只携带值，不能把 UI 回调送到模拟线程。</summary>
internal abstract record CivilizationCommand
{
	private CivilizationCommand() { }

	internal sealed record Play : CivilizationCommand;
	internal sealed record Pause : CivilizationCommand;
	internal sealed record Step : CivilizationCommand;
	internal sealed record Seek(long TargetTurn) : CivilizationCommand;
	internal sealed record SetSpeed(double TurnsPerSecond) : CivilizationCommand;
	internal sealed record Recover : CivilizationCommand;
}
