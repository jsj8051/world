using System;
using World.Data;
using World.Logic;

namespace World.Application.Civilization;

/// <summary>单一所有者的回合调度。时钟提供经过的秒数，快进和补算每次只走一轮，轮间可处理命令。</summary>
internal sealed class CivilizationPlayback(CivilizationSimulation simulation)
{
	double _speed = 1;
	double _pendingTurns;
	int _target;
	bool _resumeAfterSeek;
	string _error;

	internal EvolutionControlStatus Status { get; private set; } = EvolutionControlStatus.Paused;

	internal double SecondsUntilTurn => Status switch
	{
		EvolutionControlStatus.Playing => Math.Max(0, 1 - _pendingTurns) / _speed,
		EvolutionControlStatus.Seeking => 0,
		_ => double.PositiveInfinity,
	};

	internal void Elapse(double seconds)
	{
		if (Status == EvolutionControlStatus.Playing) _pendingTurns += seconds * _speed;
	}

	internal void Apply(CivilizationCommand command)
	{
		_error = null;
		switch (command)
		{
			case CivilizationCommand.Play when Status == EvolutionControlStatus.Paused:
				Status = EvolutionControlStatus.Playing;
				break;
			case CivilizationCommand.Pause:
				Status = EvolutionControlStatus.Paused;
				_pendingTurns = 0;
				break;
			case CivilizationCommand.Step when Status == EvolutionControlStatus.Paused:
				simulation.AdvanceTurn();
				break;
			case CivilizationCommand.Seek seek when Status != EvolutionControlStatus.Seeking:
				BeginSeek(seek.TargetTurn);
				break;
			case CivilizationCommand.SetSpeed speed:
				if (double.IsFinite(speed.TurnsPerSecond) && speed.TurnsPerSecond > 0)
					_speed = speed.TurnsPerSecond;
				else _error = "速度必须为正的有限数。";
				break;
		}
	}

	void BeginSeek(long target)
	{
		if (target < simulation.Turn) _error = $"只能向前跳转。当前为第 {simulation.Turn} 年。";
		else if (target == simulation.Turn) _error = $"目标是当前回合（第 {simulation.Turn} 年）。";
		else if (target > int.MaxValue) _error = $"目标回合不能超过 {int.MaxValue}。";
		else
		{
			_target = (int)target;
			_resumeAfterSeek = Status == EvolutionControlStatus.Playing;
			_pendingTurns = 0;
			Status = EvolutionControlStatus.Seeking;
		}
	}

	internal bool AdvanceIfDue()
	{
		if (SecondsUntilTurn > 0) return false;
		simulation.AdvanceTurn();
		if (Status == EvolutionControlStatus.Playing) _pendingTurns--;
		else if (simulation.Turn == _target)
			Status = _resumeAfterSeek ? EvolutionControlStatus.Playing : EvolutionControlStatus.Paused;
		return true;
	}

	internal CivilizationFrame CommitFrame()
	{
		var frame = new CivilizationFrame(simulation.Capture(), Status, _error);
		simulation.CommitTurn();
		return frame;
	}

	/// <summary>保留播放倍率，清掉故障前的跳转目标和未结算时间。</summary>
	internal void RestoreLastFrame()
	{
		simulation.RestoreCommittedTurn();
		_target = 0;
		_resumeAfterSeek = false;
		_pendingTurns = 0;
		_error = null;
		Status = EvolutionControlStatus.Paused;
	}
}
