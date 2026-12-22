using Godot;
using World.Application.Loading;
using World.Application.Generation;
using World.Data.Generation;

namespace World.Tests;

/// <summary>
/// 世界生成流程端到端检查：不经页面，直接驱动 <see cref="WorldGenerationFlow"/> 跑后台 Job，
/// 等待轮询到终态并统计主线程最大停顿。
/// 用法：godot --headless --path . res://tests/scenes/WorldGenerationLoadCheck.tscn
/// </summary>
public partial class WorldGenerationLoadCheck : Node
{
	public override async void _Ready()
	{
		using var flow = WorldGenerationFlow.CreateProduction(new GenerationConfig());

		ulong started = Time.GetTicksMsec();
		ulong last = started;
		ulong maxGap = 0;
		var outcome = LoadOutcome<WorldGenerationResult>.Running;
		flow.Start();
		while (outcome.State == LoadState.Running && Time.GetTicksMsec() - started < 120_000)
		{
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			ulong now = Time.GetTicksMsec();
			if (now - last > maxGap) maxGap = now - last;
			last = now;
			outcome = flow.Poll();
		}

		bool ok = outcome.State == LoadState.Succeeded
			&& outcome.Result?.Source.Facts is { Ball.Res: WorldGenerationPresets.ProductionRes, EnvironmentByCell.Count: > 0,
				Rivers.SeasonalRunoffKm3.Length: > 0 };
		GD.Print($"[GEN-CHECK] ok={ok} state={outcome.State} ms={Time.GetTicksMsec() - started} maxGap={maxGap}");
		GetTree().Quit(ok ? 0 : 1);
	}
}
