using System;
using System.Diagnostics;
using System.Threading;
using World.Data;
using World.Data.Civilization;
using World.Logic;
using World.Utils;

namespace World.Application.Civilization;

/// <summary>一局文明演化的后台执行环境。只有这一条线程持有可变模拟，外部只收发值命令和完整帧。</summary>
internal sealed class CivilizationSession : IDisposable
{
	static readonly TimeSpan SeekReportInterval = TimeSpan.FromMilliseconds(100);
	readonly CommandMailbox<CivilizationCommand, CivilizationFrame> _mailbox =
		new(new CivilizationFrame(null, EvolutionControlStatus.Uninitialized));

	internal CivilizationConnection Connection { get; }

	internal CivilizationSession(IWorldFactsSource world, CivilizationConfig config)
	{
		ArgumentNullException.ThrowIfNull(world);
		ArgumentNullException.ThrowIfNull(config);
		config.Validate();
		WorldFacts facts = world.Facts ?? throw new InvalidOperationException("世界事实尚未发布。");
		int seed = config.Seed;
		Connection = new CivilizationConnection(_mailbox.Post, _mailbox.ReadLatest);
		var worker = new Thread(() => Run(facts, seed)) { IsBackground = true, Name = "Civilization" };
		worker.Start();
	}

	void Run(WorldFacts facts, int seed)
	{
		while (!_mailbox.IsClosed)
		{
			try
			{
				var simulation = CreateSimulation(facts, seed);
				// 故障恢复从相同种子重放到最后发布的完整回合，避免继续使用部分写入的状态。
				int restoredTurn = _mailbox.ReadLatest().Snapshot?.Turn ?? 0;
				while (!_mailbox.IsClosed && simulation.Turn < restoredTurn) simulation.AdvanceTurn();
				if (!_mailbox.IsClosed) RunPlayback(new CivilizationPlayback(simulation));
				return;
			}
			catch (Exception error)
			{
				WaitForRecovery(error);
			}
		}
	}

	void WaitForRecovery(Exception error)
	{
		var snapshot = _mailbox.ReadLatest().Snapshot;
		_mailbox.Publish(new CivilizationFrame(snapshot, EvolutionControlStatus.Faulted, error.Message));
		while (_mailbox.Wait(Timeout.Infinite, out var command))
		{
			if (command is not CivilizationCommand.Recover) continue;
			_mailbox.Publish(new CivilizationFrame(snapshot, EvolutionControlStatus.Uninitialized));
			return;
		}
	}

	static CivilizationSimulation CreateSimulation(WorldFacts facts, int seed)
	{
		float[] capacity = SettlementCapacityField.Build(facts.Ball, facts.FinalLand, facts.BiomeByCell,
			facts.TemperatureC, facts.PrecipitationMm, facts.FinalDistToCoast,
			facts.SpatialIndex.NearestRiverDistHops);
		return new CivilizationSimulation(facts.Ball, capacity, CivilizationRules.Default, seed);
	}

	void RunPlayback(CivilizationPlayback playback)
	{
		_mailbox.Publish(playback.Capture());
		long lastTick = Stopwatch.GetTimestamp();
		long lastReport = lastTick;
		while (_mailbox.Wait(WaitMilliseconds(playback.SecondsUntilTurn, lastTick), out var command))
		{
			long now = Stopwatch.GetTimestamp();
			playback.Elapse(Stopwatch.GetElapsedTime(lastTick, now).TotalSeconds);
			lastTick = now;
			if (command != null) playback.Apply(command);
			else
			{
				if (!playback.AdvanceIfDue()) continue;
				if (playback.Status == EvolutionControlStatus.Seeking
					&& Stopwatch.GetElapsedTime(lastReport, now) < SeekReportInterval) continue;
			}
			_mailbox.Publish(playback.Capture());
			lastReport = now;
		}
	}

	// 暂停时休眠。播放时扣除上一轮计算和发布耗时，快进时只检查队列。
	static int WaitMilliseconds(double secondsUntilTurn, long lastTick)
	{
		if (double.IsPositiveInfinity(secondsUntilTurn)) return Timeout.Infinite;
		if (secondsUntilTurn <= 0) return 0;
		double remaining = secondsUntilTurn - Stopwatch.GetElapsedTime(lastTick).TotalSeconds;
		return (int)Math.Clamp(Math.Ceiling(remaining * 1000), 0, int.MaxValue);
	}

	public void Dispose() => _mailbox.Close();
}
