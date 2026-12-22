using System;
using System.Collections.Generic;
using System.Linq;

namespace World.Utils;

/// <summary>标识是连接端点的名字，契约说明可替换来源必须满足的条件。</summary>
internal abstract class FlowPort(string id, Type type, string meaning, string unit, string space, string time)
{
	internal string Id { get; } = id;
	internal Type DataType { get; } = type;
	internal string Meaning { get; } = meaning;
	internal string Unit { get; } = unit;
	internal string Space { get; } = space;
	internal string Time { get; } = time;

	internal bool Matches(FlowPort source) => DataType == source.DataType && Meaning == source.Meaning
		&& Unit == source.Unit && Space == source.Space && Time == source.Time;

	internal void Require(FlowPort source, string step)
	{
		if (!Matches(source))
			throw new ArgumentException($"{step} 输入 {Id} 与 {source.Id} 的类型、语义、单位、空间或时间不符");
	}
}

internal sealed class FlowPort<T>(string id, string meaning, string unit, string space, string time)
	: FlowPort(id, typeof(T), meaning, unit, space, time) where T : class;

internal sealed class FlowValues(IReadOnlyDictionary<FlowPort, FlowPort> links, Dictionary<string, object> values)
{
	internal T Read<T>(FlowPort<T> input) where T : class =>
		links.TryGetValue(input, out var source) ? (T)values[source.Id]
			: throw new InvalidOperationException($"步骤未声明输入 {input.Id}");
}

internal sealed record FlowOperation(string Rule, string Parameters, Func<FlowValues, object> Execute);

/// <summary>先连接、再从目标反查。只对目标实际需要的步骤做绑定，未声明的输入不可读。</summary>
internal sealed class FlowDefinition
{
	sealed record Node(FlowPort Output, Dictionary<FlowPort, FlowPort> Inputs, Func<FlowOperation> Bind);
	readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal);

	internal void Add<T>(FlowPort<T> output, FlowPort[] inputs,
		Func<(string Rule, string Parameters, Func<FlowValues, T> Execute)> bind) where T : class
	{
		FlowOperation Bind()
		{
			var (rule, parameters, execute) = bind();
			if (string.IsNullOrWhiteSpace(rule) || parameters == null || execute == null)
				throw new ArgumentException($"{output.Id} 缺少计算实现、版本或参数");
			return new FlowOperation(rule, parameters, execute);
		}
		if (inputs.Select(p => p.Id).Distinct().Count() != inputs.Length)
			throw new ArgumentException($"{output.Id} 存在重复输入端口");
		if (!_nodes.TryAdd(output.Id, new Node(output, inputs.ToDictionary(p => p, p => p), Bind)))
			throw new ArgumentException($"{output.Id} 存在多个写入者");
	}

	internal void Remove(string step)
	{
		if (!_nodes.Remove(step)) throw new ArgumentException($"找不到步骤 {step}");
	}

	internal void Connect(string step, string input, string source)
	{
		if (!_nodes.TryGetValue(step, out var node) || !_nodes.TryGetValue(source, out var producer))
			throw new ArgumentException($"连接 {step}.{input} 缺少来源 {source} 或消费步骤");
		var port = node.Inputs.Keys.SingleOrDefault(p => p.Id == input)
			?? throw new ArgumentException($"{step} 没有输入 {input}");
		port.Require(producer.Output, step);
		node.Inputs[port] = producer.Output;
	}

	internal FlowPlan Compile(FlowPort goal, FlowCache prior = null)
	{
		var ordered = new List<FlowStep>();
		var visiting = new HashSet<string>();
		var done = new Dictionary<string, FlowStep>();
		FlowStep Visit(FlowPort port, string consumer)
		{
			if (!_nodes.TryGetValue(port.Id, out var node))
				throw new ArgumentException($"{consumer} 缺少输入 {port.Id}");
			port.Require(node.Output, consumer);
			if (done.TryGetValue(port.Id, out var existing)) return existing;
			if (!visiting.Add(port.Id)) throw new ArgumentException($"{consumer} 到 {port.Id} 存在未定义的反馈环");
			var dependencies = node.Inputs.Values.Select(source => Visit(source, port.Id)).ToArray();
			var operation = node.Bind();
			var links = new Dictionary<FlowPort, FlowPort>(node.Inputs);
			var step = new FlowStep(node.Output, links, operation, dependencies, prior?.Find(port.Id));
			ordered.Add(step);
			done.Add(port.Id, step);
			visiting.Remove(port.Id);
			return step;
		}
		Visit(goal, "目标");
		return new FlowPlan(ordered.ToArray());
	}
}
