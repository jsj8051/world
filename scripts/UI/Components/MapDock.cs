using Godot;
using System.Collections.Generic;
using World.Render;

namespace World.UI.Components;

/// <summary>地图坞负责排版与悬停展开。当前视距和内容由外部绑定提供。</summary>
public partial class MapDock : PanelContainer
{
	[Signal] public delegate void ModeSelectedEventHandler(int modeId);
	[Signal] public delegate void ParameterSelectedEventHandler(int paramIndex);
	[Signal] public delegate void VariantSelectedEventHandler(int variantIndex);

	const float SlideSeconds = 0.20f;
	MapChoiceRow _modes;
	MapChoiceRow _parameters;
	MapChoiceRow _variants;
	MapLegendView _legend;
	Control _header;
	Label _title;
	Label _zoom;
	Label _summary;
	Button _pin;
	float _expanded;

	public override void _Ready()
	{
		_header = GetNode<Control>("%HeadRow");
		_title = GetNode<Label>("%Title");
		_zoom = GetNode<Label>("%Zoom");
		_summary = GetNode<Label>("%Summary");
		_pin = GetNode<Button>("%Pin");
		_pin.MouseDefaultCursorShape = CursorShape.PointingHand;
		_pin.Toggled += pinned =>
		{
			_pin.Text = pinned ? "已固定" : "固定";
			_pin.TooltipText = pinned ? "取消固定，移开鼠标后收起" : "固定面板，移开鼠标后保持展开";
		};
		var options = GetNode<VBoxContainer>("%Options");
		var modeRow = GetNode<HBoxContainer>("%ModeRow");
		_legend = new MapLegendView();
		options.AddChild(_legend);
		_variants = new MapChoiceRow(options, index => EmitSignal(SignalName.VariantSelected, index));
		_parameters = new MapChoiceRow(options, index => EmitSignal(SignalName.ParameterSelected, index));
		_modes = new MapChoiceRow(modeRow, index => EmitSignal(SignalName.ModeSelected, index));
		// 从屏幕底边向上添加内容，换模式时按钮仍留在鼠标下方。
		options.MoveChild(modeRow, -1);
		MinimumSizeChanged += PositionDock;
		PositionDock();
	}

	internal void BindModes(IReadOnlyList<string> names) => _modes.SetOptions(names, 0);

	internal void SetOptions(int mode, string parameterLabel, IReadOnlyList<string> parameters, int parameter,
		string variantLabel, IReadOnlyList<string> variants, int variant)
	{
		_modes.Select(mode);
		_parameters.SetOptions(parameters, parameter, parameterLabel);
		_variants.SetOptions(variants, variant, variantLabel);
	}

	internal void SetHeading(string title, string zoom, MapLegend legend)
	{
		_title.Text = title;
		_zoom.Text = zoom;
		_legend.Display(legend);
	}

	internal void SetSummary(string summary)
	{
		_summary.Text = summary;
		_summary.TooltipText = summary;
	}

	public override void _Process(double delta)
	{
		bool open = _pin.ButtonPressed || GetGlobalRect().HasPoint(GetGlobalMousePosition());
		float next = Mathf.MoveToward(_expanded, open ? 1f : 0f, (float)delta / SlideSeconds);
		if (next == _expanded) return;
		_expanded = next;
		PositionDock();
	}

	void PositionDock()
	{
		float height = GetCombinedMinimumSize().Y;
		float collapsed = _header.GetCombinedMinimumSize().Y + GetThemeStylebox("panel").GetMargin(Side.Top);
		float top = -Mathf.Lerp(collapsed, height, Mathf.SmoothStep(0, 1, _expanded));
		OffsetTop = top;
		OffsetBottom = top + height;
	}
}
