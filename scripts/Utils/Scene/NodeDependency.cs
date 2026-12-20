using System.Collections.Generic;
using Godot;                 // Node / NodePath —— 仅类型与结构，零 GD.* 调用（见 class 注释）

namespace World.Utils;

/// <summary>
/// 场景依赖解析：把"<c>[Export] NodePath</c> → 已解析且类型正确的节点"收成一处，供各管理器复用。
/// <para>依赖必须声明为 <c>NodePath</c>，不能改成直接节点引用：本项目跨层依赖全都指向另一个 packed scene 的根，
/// 而 Godot 的直接引用导出不跨场景边界绑定（实测改成直接引用后启动即 null 抛异常）。</para>
/// <para>本类只做结构性判断，不得出现 <c>GD.*</c>：那是运行期引擎调用，在无 Godot 宿主的单测进程里会进程级崩溃。
/// 诊断归调用方（装配层负责报出来）。</para>
/// </summary>
public static class NodeDependency
{
	/// <summary>
	/// 取一个必需依赖：路径空 / 解析不到 / 类型不符 ⇒ 抛（启动即失败，别留到运行中途）。
	/// <para>用法：<c>Planet = Require&lt;WorldGenPlanet&gt;(PlanetPath, nameof(PlanetPath));</c></para>
	/// <para>异常前缀自动取宿主类型名，不必手写 <c>[XXXMANAGER]</c> 标签。</para>
	/// </summary>
	/// <param name="host">解析起点（调用它的那个管理器节点；扩展方法的 <c>this</c>）。</param>
	/// <param name="path">在检视面板里指向目标节点的导出路径。</param>
	/// <param name="label">报错时显示的名字（约定传 <c>nameof(那个属性)</c>）。</param>
	public static T Require<T>(this Node host, NodePath path, string label) where T : Node
	{
		var who = host.GetType().Name;

		if (path == null || path.IsEmpty)
			throw new System.InvalidOperationException($"[{who}] 依赖未配置：{label}（在检视面板里指向对应节点）");

		var node = host.GetNodeOrNull(path);
		if (node == null)
			throw new System.InvalidOperationException($"[{who}] 依赖解析失败：{label} → `{path}`（场景里没有这个节点？）");

		if (node is not T typed)
			throw new System.InvalidOperationException(
				$"[{who}] 依赖类型不符：{label} → `{path}` 是 {node.GetType().Name}，期望 {typeof(T).Name}");

		return typed;
	}

	/// <summary>
	/// 编辑器侧依赖校验：与 <see cref="Require{T}"/> 同判据，不抛而是攒成警告，
	/// 供管理器在 <c>_GetConfigurationWarnings()</c> 里汇总，打开根节点就能看全整棵树的接线问题。
	/// </summary>
	/// <param name="host">校验起点（调用它的那个节点）。</param>
	/// <param name="path">导出路径。</param>
	/// <param name="label">显示名（约定 <c>nameof(属性)</c>）。</param>
	/// <param name="warnings">累加目标（调用方自己的列表）。</param>
	public static void Check<T>(this Node host, NodePath path, string label, List<string> warnings)
		where T : Node
	{
		if (warnings == null) return;

		if (path == null || path.IsEmpty) { warnings.Add($"{label} 未配置"); return; }

		var node = host.GetNodeOrNull(path);
		if (node == null) { warnings.Add($"{label} → `{path}` 找不到"); return; }
		if (node is not T) warnings.Add($"{label} → `{path}` 类型应为 {typeof(T).Name}");
	}
}
