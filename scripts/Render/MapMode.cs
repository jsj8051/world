using Godot;
using System.Collections.Generic;
using World.Logic;

namespace World.Render;

/// <summary>
/// 地图模式固定引用一组图层，提供表面逐格取色和地图坞参数、变体选项。
/// 控制器拥有可编辑的选项，后台取色只使用提交时独立的模式副本。
/// </summary>
public abstract class MapMode
{
	IWorldFactsSource _source;

	protected MapMode(MapModeLayers layers, IWorldFactsSource source = null)
	{
		Layers = layers ?? throw new System.ArgumentNullException(nameof(layers));
		_source = source;
	}

	public MapModeLayers Layers { get; }
	public bool Shows(MapOverlay layer, MapZoomLevel zoom) => Layers.RuleFor(layer)?.OpacityAt(this, zoom) > 0f;

	protected internal WorldFacts Facts => _source?.Facts;

	/// <summary>冻结数据来源与标量选项。派生模式中的引用字段必须只读共享。</summary>
	internal MapMode Capture(WorldFacts facts)
	{
		var copy = (MapMode)MemberwiseClone();
		copy._source = new FixedWorldFactsSource(facts);
		return copy;
	}

	public abstract string Name { get; }       // 按钮文案 / 诊断按名定位（单一事实源）

	/// <summary>包含当前选项的标题，供地图坞和点选卡共用。</summary>
	internal string DisplayName
	{
		get
		{
			string title = Name;
			if (ParameterOptions is { Count: > 0 } parameters) title += " · " + parameters[ParameterIndex];
			if (VariantOptions is { Count: > 0 } variants) title += " · " + variants[VariantIndex];
			return title;
		}
	}

	public abstract Color CellColorAt(int i);  // sRGB 意图色（视图烘纹理时统一转 linear）

	/// <summary>切换选项时，只有能确定逐格颜色完全相同的模式才允许沿用已显示的底图。</summary>
	internal virtual bool CanReuseCellColorsFrom(MapMode displayed) => false;

	/// <summary>参数按钮文案，空值表示无参数行。</summary>
	public virtual IReadOnlyList<string> ParameterOptions => null;
	public virtual string ParameterLabel => "参数";

	/// <summary>当前参数下标（对应 <see cref="ParameterOptions"/>；无参数模式恒 0）。</summary>
	public virtual int ParameterIndex => 0;

	protected static IReadOnlyList<string> MonthOptions(string annualLabel) => System.Array.AsReadOnly(new[]
		{ annualLabel, "1月", "2月", "3月", "4月", "5月", "6月", "7月", "8月", "9月", "10月", "11月", "12月" });

	/// <summary>季节图层读取的月份。0 表示全年。</summary>
	public virtual int SelectedMonth => 0;

	/// <summary>设置参数（坞参数按钮 → 控制器调；随后控制器负责触发重烘）。</summary>
	public virtual void SetParameter(int index) { }

	/// <summary>变体轴（null = 无变体行）：与 <see cref="ParameterOptions"/> 正交。
	/// 例：风场 = 地面 / 低空 / 自由；参数行仍是"年均 + 1–12 月"。</summary>
	public virtual IReadOnlyList<string> VariantOptions => null;
	public virtual string VariantLabel => "变体";

	/// <summary>当前变体下标（对应 <see cref="VariantOptions"/>；无变体模式恒 0）。</summary>
	public virtual int VariantIndex => 0;

	/// <summary>设置变体（坞变体按钮 → 控制器调；随后控制器触发重烘）。</summary>
	public virtual void SetVariant(int index) { }

	/// <summary>读取当前选项和目标视距对应的图例。没有图例的模式省略图例区。</summary>
	public virtual MapLegend LegendAt(MapZoomLevel zoom) => null;
}
