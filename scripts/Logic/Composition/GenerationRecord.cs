using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

public sealed record GenerationStep(string Output, string Rule, string Parameters, IReadOnlyList<string> Inputs,
	Guid Revision, string Reason, string Status, double? Milliseconds);

/// <summary>独立于 v4 地图的生成凭据。只保留参数、连接和执行条件，不保留列或计算对象。</summary>
public sealed record GenerationRecord(Guid WorldId, Guid TaskId, string Flow, int Version, string Target,
	int Resolution, float Radius, string CellOrder, StaticTerrainStyle Preset, ContinentLayout Layout,
	int Seed, string SeedUses, string Parameters, string Runtime, string Status, IReadOnlyList<GenerationStep> Steps)
{
	internal const string StaticFlow = "static-geography";
	internal const int CurrentVersion = 1;
	internal static string OrderOf(Ball grid) =>
		Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(grid.CellIds.AsSpan())));
	internal static string ExecutionPlatform => $"{RuntimeInformation.FrameworkDescription}/{RuntimeInformation.ProcessArchitecture}/{RuntimeInformation.OSDescription}";

	public string ToJson() => JsonSerializer.Serialize(this);

	public static GenerationRecord FromJson(string json) =>
		JsonSerializer.Deserialize<GenerationRecord>(json, new JsonSerializerOptions
		{
			UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		}) ?? throw new ArgumentException("生成记录为空");

	internal WorldGenerationPlan Restore(Ball grid)
	{
		if (Flow != StaticFlow || Version != CurrentVersion || Status != "完成" || Target != GeographyFlow.World.Id)
			throw new ArgumentException("生成记录缺少可重放的整图流程、版本或成功结果");
		if (WorldId == Guid.Empty || TaskId == Guid.Empty)
			throw new ArgumentException("重放缺少世界或任务标识");
		if (Runtime != ExecutionPlatform)
			throw new ArgumentException("生成记录的运行环境与当前平台不一致");
		if (Resolution != grid.Res || Radius != grid.Radius || CellOrder != OrderOf(grid))
			throw new ArgumentException("生成记录的网格、半径或格序不一致");
		if (string.IsNullOrEmpty(Parameters) || Steps == null || Steps.Count == 0)
			throw new ArgumentException("重放缺少有效参数或步骤连接");
		var spec = JsonSerializer.Deserialize<WorldSpec>(Parameters);
		if (spec == null || spec.Seed != Seed || JsonSerializer.Serialize(spec) != Parameters)
			throw new ArgumentException("重放缺少完整配置、规则标识或版本");
		var plan = new WorldGenerationPlan(spec, Preset);
		if (plan.Settings.Layout != Layout || JsonSerializer.Serialize(plan.Settings.Parameters) != Parameters)
			throw new ArgumentException("重放布局或实际算法选择与记录不一致");
		return plan;
	}

	internal void ValidateConnections(FlowPlan plan)
	{
		if (plan.Steps.Count != Steps.Count)
		{
			var missing = plan.Steps.Select(s => s.Output.Id).Except(Steps.Select(s => s?.Output));
			throw new ArgumentException($"流程步骤数量不符，缺少 {string.Join(",", missing)}");
		}
		for (int i = 0; i < Steps.Count; i++)
		{
			var expected = Steps[i];
			var actual = plan.Steps[i];
			if (expected == null || expected.Revision == Guid.Empty || expected.Status != "完成" || expected.Output != actual.Output.Id
				|| expected.Rule != actual.Operation.Rule || expected.Parameters != actual.Operation.Parameters
				|| expected.Inputs == null || !expected.Inputs.SequenceEqual(Connections(actual)))
				throw new ArgumentException($"重放步骤 {actual.Output.Id} 缺少规则、参数、版本或必要连接");
		}
	}

	internal static string[] Connections(FlowStep step) =>
		step.Inputs.Select(p => $"{p.Key.Id}={p.Value.Id}").ToArray();
}

internal sealed class GenerationLog
{
	readonly GenerationStep[] _steps;
	readonly GenerationRecord _record;
	readonly bool _timing;
	int _cursor;
	long _start;

	internal GenerationLog(FlowPlan plan, Ball grid, Guid world, WorldGenerationSettings settings, string seedUses, bool timing)
	{
		_timing = timing;
		_steps = plan.Steps.Select(step => new GenerationStep(step.Output.Id, step.Operation.Rule,
			step.Operation.Parameters, Array.AsReadOnly(GenerationRecord.Connections(step)), step.Revision,
			step.Reason, "未执行", null)).ToArray();
		_record = new GenerationRecord(world, Guid.NewGuid(), GenerationRecord.StaticFlow, GenerationRecord.CurrentVersion,
			_steps[^1].Output, grid.Res, grid.Radius, GenerationRecord.OrderOf(grid), settings.Preset, settings.Layout,
			settings.Seed, seedUses, JsonSerializer.Serialize(settings.Parameters), GenerationRecord.ExecutionPlatform,
			"执行中", Array.AsReadOnly(_steps));
	}

	internal void Start()
	{
		if (_timing) _start = Stopwatch.GetTimestamp();
		_steps[_cursor] = _steps[_cursor] with { Status = "执行中" };
	}

	internal void Complete(FlowStep step)
	{
		_steps[_cursor] = _steps[_cursor] with
		{
			Status = "完成",
			Milliseconds = _timing ? Stopwatch.GetElapsedTime(_start).TotalMilliseconds : null,
		};
		_cursor++;
	}

	internal GenerationRecord Finish(string status)
	{
		if (_cursor < _steps.Length && _steps[_cursor].Status == "执行中")
			_steps[_cursor] = _steps[_cursor] with { Status = status };
		return _record with { Status = status };
	}
}
