using System;
using System.Collections.Generic;
using World.Logic;

namespace World.Render;

/// <summary>
/// 风场底图只区分海陆。动态风丝读取当前月份和风层，疏密表示风速，移动方向表示风向。
/// </summary>
public sealed class WindMode : LandAndSeaMode
{
	static readonly WindKind[] Kinds = { WindKind.Surface, WindKind.Low, WindKind.Free };
	static readonly string[] KindNames = { "地面", "低空", "自由大气" };
	// 合成矢量接近零时流线与点选卡都不标方向，年均标量风速仍然有效。
	internal const float DirectionThreshold = 1e-4f;

	static readonly IReadOnlyList<string> Months = MonthOptions("年均");

	int _month;
	int _variant;  // 0 = 地面 / 1 = 低空 / 2 = 自由

	public WindMode(IWorldFactsSource source) : base(WorldMapLayers.Wind, source) { }

	public override string Name => "风场";

	/// <summary>当前参数对应的月份（0 = 年均）。</summary>
	public override int SelectedMonth => ParameterIndex;

	/// <summary>当前风丝所用的风层。</summary>
	public WindKind SelectedKind => Kinds[_variant];

	public override IReadOnlyList<string> ParameterOptions => Months;
	public override int ParameterIndex => _month;
	public override void SetParameter(int index) => _month = Math.Clamp(index, 0, Months.Count - 1);

	public override IReadOnlyList<string> VariantOptions => KindNames;

	public override int VariantIndex => _variant;

	public override void SetVariant(int index) => _variant = Math.Clamp(index, 0, Kinds.Length - 1);

	public override string ParameterLabel => "月份";
	public override string VariantLabel => "风层";

	public override MapLegend LegendAt(MapZoomLevel zoom) => new SymbolLegend(
		"箭头表示风向，同一视距下强风更密", [
			new("陆地", LandColor), new("海洋", SeaColor),
			new("风向", WindLineBuilder.LineColor, LegendMark.Arrow),
			new("弱风", WindLineBuilder.LineColor, LegendMark.SparseFlow),
			new("强风", WindLineBuilder.LineColor, LegendMark.DenseFlow)]);
}
