using System;
using System.Collections.Generic;
using Godot;
using World.Logic;

namespace World.Render;

/// <summary>分级专题图。按需要为当前显示月份制作等级纹理，地图本身只保留年度和季节类别。</summary>
public abstract class EnvironmentLevelMode : MapMode
{
	readonly LegendKey[] _keys;
	readonly string _summary;
	int _month;
	readonly ScalarSurfaceRule _field;

	protected EnvironmentLevelMode(MapModeLayers layers, IWorldFactsSource source, string summary, LegendKey[] keys)
		: base(layers, source)
	{
		_field = (ScalarSurfaceRule)layers.SurfaceRule;
		_keys = keys;
		_summary = summary;
	}

	protected virtual bool Seasonal => true;
	static readonly IReadOnlyList<string> Months = MonthOptions("全年");
	public override IReadOnlyList<string> ParameterOptions => Seasonal ? Months : null;
	public override int SelectedMonth => _month;
	public override int ParameterIndex => _month;
	public override void SetParameter(int index) => _month = Seasonal ? Math.Clamp(index, 0, 12) : 0;
	public override string ParameterLabel => "月份";
	public override MapLegend LegendAt(MapZoomLevel zoom) => new SymbolLegend(_summary, _keys);
	internal string LabelAt(int i, int month) => _keys[_field.LevelAt(Facts, i, month)].Label;
	public override Color CellColorAt(int i)
		=> _field.Scale.ColorAt(_field.LevelAt(Facts, i, _month), Facts.FinalLand[i]);

	protected static ScalarScale Palette(LegendKey[] keys, bool seasonal = true)
		=> new(0, keys.Length - 1, (v, land) =>
		{
			Color color = keys[(int)MathF.Round(v)].Color;
			return seasonal ? ClimateSurfaceColor.Apply(color, land) : color;
		});
}
