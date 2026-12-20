using System;
using World.Application.Civilization;

namespace World.Application.Pages;

/// <summary>将面板输入翻译为值命令。处理结果随下一份已发布帧返回。</summary>
internal sealed class CivilizationEvolutionController(Action<CivilizationCommand> post)
{
	internal void Play() => post(new CivilizationCommand.Play());
	internal void Pause() => post(new CivilizationCommand.Pause());
	internal void Step() => post(new CivilizationCommand.Step());
	internal void ConfirmFault() => post(new CivilizationCommand.Recover());
	internal void Seek(long targetTurn) => post(new CivilizationCommand.Seek(targetTurn));
	internal void SetSpeed(double turnsPerSecond) => post(new CivilizationCommand.SetSpeed(turnsPerSecond));
}
