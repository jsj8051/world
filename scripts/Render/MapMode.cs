using Godot;
using System.Collections.Generic;
using System.Threading;
using World.Logic;

namespace World.Render;

/// <summary>
/// 地图着色模式：回答"第 i 格画什么颜色"，并提供坞上的参数行 / 变体行，
/// 控制器拥有可编辑的选项，后台取色只使用提交时独立的模式副本。
/// <para>固定物理域模式在 <see cref="ScaleCaption"/> 声明域与单位，禁止 min-max 自动拉伸，
/// 否则跨世界不可比较；自适应域模式在 <see cref="BeginBake"/> 刷新 min-max。
/// 参数只改"取哪个值"，不改生产公式、不为显示改数据。</para>
/// <para>模式身份 = <c>WorldGenMapModes.CreateAll</c> 返回列表的下标（注册序 = 坞按钮序）。
/// 若将来需要跨会话稳定的模式引用（存档 / 分享链接 / 数字定位），引入稳定 key（<see cref="Name"/> 或 enum），
/// 不要退回手工编号。</para>
/// </summary>
public abstract class MapMode
{
	sealed record FixedSource(WorldFacts Facts) : IWorldFactsSource;
	IWorldFactsSource _source;

	protected MapMode(IWorldFactsSource source = null) => _source = source;
	protected internal WorldFacts Facts => _source?.Facts;

	/// <summary>冻结数据来源与标量选项。派生模式中的引用字段必须只读共享，或由副本在 BeginBake 中重新分配。</summary>
	internal MapMode Capture(WorldFacts facts)
	{
		var copy = (MapMode)MemberwiseClone();
		copy._source = new FixedSource(facts);
		return copy;
	}

	public abstract string Name { get; }       // 按钮文案 / 诊断按名定位（单一事实源）

	public abstract Color CellColorAt(int i);  // sRGB 意图色（视图烘纹理时统一转 linear）

	/// <summary>参数化模式的选项表（null = 无参数行）；选项文字即参数按钮文案。
	/// 例：温度 = [年均, 1月…12月]；季节气候 = 9 个派生指标。</summary>
	public virtual IReadOnlyList<string> ParameterOptions => null;

	/// <summary>当前参数下标（对应 <see cref="ParameterOptions"/>；无参数模式恒 0）。</summary>
	public virtual int ParameterIndex => 0;

	/// <summary>季节图层读取的月份。0 表示全年。</summary>
	public virtual int SelectedMonth => 0;

	/// <summary>设置参数（坞参数按钮 → 控制器调；随后控制器负责触发重烘）。</summary>
	public virtual void SetParameter(int index) { }

	/// <summary>变体轴（null = 无变体行）：与 <see cref="ParameterOptions"/> 正交。
	/// 例：风场 = 地面 / 低空 / 自由；参数行仍是"年均 + 1–12 月"。</summary>
	public virtual IReadOnlyList<string> VariantOptions => null;

	/// <summary>当前变体下标（对应 <see cref="VariantOptions"/>；无变体模式恒 0）。</summary>
	public virtual int VariantIndex => 0;

	/// <summary>设置变体（坞变体按钮 → 控制器调；随后控制器触发重烘）。</summary>
	public virtual void SetVariant(int index) { }

	/// <summary>色标说明（坞图例行文案；null = 不显示）。固定物理域模式在此声明域与单位。</summary>
	public virtual string ScaleCaption => null;

	/// <summary>每次重烘颜色纹理前调用一次（自适应域模式在此刷新 min-max；O(n) 扫一遍可忽略）。</summary>
	public virtual void BeginBake(CancellationToken token = default) => token.ThrowIfCancellationRequested();
}
