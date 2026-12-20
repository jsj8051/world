using System;
using System.Collections.Generic;

namespace World.Data;

/// <summary>不可变的逐模块状态集合。每种领域载体占一个槽，载体自行冻结和校验数据。</summary>
internal sealed class SculptingModuleStates
{
	internal static SculptingModuleStates Empty { get; } = new(new Dictionary<Type, object>());
	readonly Dictionary<Type, object> _values;

	SculptingModuleStates(Dictionary<Type, object> values) => _values = values;

	internal T Find<T>() where T : class => _values.TryGetValue(typeof(T), out object value) ? (T)value : null;

	internal SculptingModuleStates With<T>(T value) where T : class
	{
		ArgumentNullException.ThrowIfNull(value);
		var values = new Dictionary<Type, object>(_values) { [typeof(T)] = value };
		return new SculptingModuleStates(values);
	}
}

/// <summary>领域输出声明本轮提交的持久状态；合并器统一收集。</summary>
internal interface IWorldSculptingStateUpdate
{
	SculptingModuleStates ApplyTo(SculptingModuleStates source);
}
