using System;
using System.Collections.Generic;
using Godot;

namespace World.UI.Components;

/// <summary>独立互斥的一组选项，复用已有按钮并保持注册顺序。</summary>
internal sealed class MapChoiceRow
{
	readonly Container _buttons;
	readonly Label _label;
	readonly Action<int> _select;
	readonly List<Button> _items = new();
	readonly ButtonGroup _group = new();
	readonly Control _row;

	internal MapChoiceRow(HBoxContainer modes, Action<int> select)
	{
		_row = _buttons = modes;
		_select = select;
	}

	internal MapChoiceRow(VBoxContainer parent, Action<int> select)
	{
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 10);
		_label = new Label { CustomMinimumSize = new Vector2(52, 0), HorizontalAlignment = HorizontalAlignment.Center };
		_label.AddThemeFontSizeOverride("font_size", 16);
		_label.AddThemeColorOverride("font_color", new Color("755a37"));
		row.AddChild(_label);
		_buttons = new HFlowContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		_buttons.AddThemeConstantOverride("h_separation", 4);
		row.AddChild(_buttons);
		parent.AddChild(row);
		_row = row;
		_select = select;
	}

	internal void SetOptions(IReadOnlyList<string> options, int selected, string label = null)
	{
		int count = options?.Count ?? 0;
		_row.Visible = count > 0;
		if (_label != null) _label.Text = label;
		for (int i = _items.Count - 1; i >= count; i--)
		{
			var button = _items[i];
			button.ButtonGroup = null;
			_buttons.RemoveChild(button);
			button.QueueFree();
			_items.RemoveAt(i);
		}
		for (int i = 0; i < count; i++)
		{
			if (_items.Count == i) AddButton(i);
			_items[i].Text = options[i];
		}
		Select(selected);
	}

	internal void Select(int selected)
	{
		if ((uint)selected < _items.Count) _items[selected].ButtonPressed = true;
	}

	void AddButton(int index)
	{
		bool mode = _label == null;
		var button = new Button
		{
			ToggleMode = true, ButtonGroup = _group,
			CustomMinimumSize = mode ? new Vector2(76, 40) : new Vector2(46, 34),
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
			MouseDefaultCursorShape = Control.CursorShape.PointingHand
		};
		if (mode) button.AddThemeFontSizeOverride("font_size", 18);
		button.Pressed += () => _select(index);
		_buttons.AddChild(button);
		_items.Add(button);
	}
}
