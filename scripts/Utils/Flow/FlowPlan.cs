using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace World.Utils;

internal sealed record CachedValue(FlowPort Output, Guid Revision, string Rule, string Parameters, string[] Inputs, object Value);

internal sealed class FlowCache
{
	readonly Dictionary<string, CachedValue> _entries = new();
	internal CachedValue Find(string id) => _entries.GetValueOrDefault(id);
	internal void Store(string id, CachedValue value) => _entries.Add(id, value);
}

internal sealed class FlowStep
{
	internal FlowPort Output { get; }
	internal IReadOnlyDictionary<FlowPort, FlowPort> Inputs { get; }
	internal FlowOperation Operation { get; }
	internal Guid Revision { get; }
	internal string Reason { get; }
	internal bool Reuse => _prior != null;
	readonly CachedValue _prior;
	readonly string[] _sources;

	internal FlowStep(FlowPort output, Dictionary<FlowPort, FlowPort> inputs, FlowOperation operation,
		FlowStep[] dependencies, CachedValue previous)
	{
		Output = output;
		Inputs = inputs;
		Operation = operation;
		_sources = inputs.Select((pair, i) => $"{pair.Key.Id}={pair.Value.Id}@{dependencies[i].Revision}").ToArray();
		string invalid = previous == null ? "无保留结果"
			: !output.Matches(previous.Output) ? "输出契约变化"
			: previous.Rule != operation.Rule ? "规则变化"
			: previous.Parameters != operation.Parameters ? "参数变化"
			: !previous.Inputs.SequenceEqual(_sources) ? "输入或连接变化" : null;
		Reason = invalid ?? "复用";
		if (invalid == null) _prior = previous;
		Revision = _prior?.Revision ?? Guid.NewGuid();
	}

	internal CachedValue Run(Dictionary<string, object> values)
	{
		if (_prior != null) return _prior;
		var result = Operation.Execute(new FlowValues(Inputs, values))
			?? throw new InvalidOperationException($"{Output.Id} 未产出结果");
		return new CachedValue(Output, Revision, Operation.Rule, Operation.Parameters, _sources, result);
	}
}

internal sealed class FlowPlan(FlowStep[] steps)
{
	internal IReadOnlyList<FlowStep> Steps => steps;

	// 普通执行在最后一个消费者完成时释放中间值。显式请求的缓存只随成功结果交付。
	internal (T Result, FlowCache Cache) Execute<T>(FlowPort<T> goal, bool retain, CancellationToken token,
		Action<FlowStep> starting = null, Action<FlowStep> completed = null, bool retainGoal = true) where T : class
	{
		if (steps[^1].Output != goal) throw new ArgumentException($"执行目标不一致 {goal.Id}");
		var remaining = steps.SelectMany(s => s.Inputs.Values).GroupBy(p => p.Id)
			.ToDictionary(g => g.Key, g => g.Count());
		var values = new Dictionary<string, object>();
		var cache = retain ? new FlowCache() : null;
		foreach (var step in steps)
		{
			token.ThrowIfCancellationRequested();
			starting?.Invoke(step);
			token.ThrowIfCancellationRequested();
			var result = step.Run(values);
			values.Add(step.Output.Id, result.Value);
			if (retainGoal || step.Output != goal) cache?.Store(step.Output.Id, result);
			foreach (var input in step.Inputs.Values)
				if (--remaining[input.Id] == 0) values.Remove(input.Id);
			completed?.Invoke(step);
		}
		token.ThrowIfCancellationRequested();
		return ((T)values[goal.Id], cache);
	}
}
