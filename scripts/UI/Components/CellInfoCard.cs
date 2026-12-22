using System;
using Godot;
using World.Application.MapViewing;

namespace World.UI.Components;

/// <summary>Displays stage-provided selection text without querying world facts.</summary>
public partial class CellInfoCard : PanelContainer
{
	MapSelectionPresenter _presenter;
	Label _heading;
	Label _id;
	Label _primary;
	HSeparator _divider;
	Label _body;
	Label _details;
	Button _expansionToggle;
	Label _expandedDetails;
	ulong? _cellId;

	public override void _Ready()
	{
		_heading = GetNode<Label>("%Heading");
		_id = GetNode<Label>("%CellId");
		_primary = GetNode<Label>("%Primary");
		_divider = GetNode<HSeparator>("%Divider");
		_body = GetNode<Label>("%CellSummary");
		_details = GetNode<Label>("%SelectionDetails");
		_expansionToggle = GetNode<Button>("%ToggleDetails");
		_expandedDetails = GetNode<Label>("%ExpandedDetails");
		_expansionToggle.Toggled += expanded => _expandedDetails.Visible = expanded;
		MinimumSizeChanged += FitContent;
		Visible = false;
	}

	// 切换模式或收起详情时仍保持左下角的锚点和边距。
	void FitContent()
	{
		Vector2 size = GetCombinedMinimumSize();
		OffsetTop = OffsetBottom - size.Y;
		OffsetRight = OffsetLeft + size.X;
	}

	internal void Bind(MapSelectionPresenter presenter)
	{
		ArgumentNullException.ThrowIfNull(presenter);
		if (_body == null) throw new InvalidOperationException("Selection card must be ready before binding.");
		Unbind();
		_presenter = presenter;
		_presenter.Changed += RefreshContent;
		RefreshContent();
	}

	public override void _ExitTree() => Unbind();

	internal void Unbind()
	{
		if (_presenter != null) _presenter.Changed -= RefreshContent;
		_presenter = null;
		_cellId = null;
		Visible = false;
	}

	void RefreshContent()
	{
		var content = _presenter?.Content;
		if (content == null)
		{
			_cellId = null;
			Visible = false;
			return;
		}
		bool expandable = !string.IsNullOrEmpty(content.ExpandedDetails);
		if (_cellId != content.CellId || !expandable) _expansionToggle.SetPressedNoSignal(false);
		_cellId = content.CellId;
		_heading.Text = content.Heading;
		_id.Text = $"#{content.CellId:X}";
		_primary.Text = content.Primary;
		_primary.Visible = !string.IsNullOrEmpty(content.Primary);
		_body.Text = content.Summary;
		_details.Text = content.Details;
		_details.Visible = !string.IsNullOrEmpty(content.Details);
		_divider.Visible = _primary.Visible || _details.Visible || expandable;
		_expansionToggle.Text = content.ExpansionCaption;
		_expansionToggle.Visible = expandable;
		_expandedDetails.Text = content.ExpandedDetails;
		_expandedDetails.Visible = expandable && _expansionToggle.ButtonPressed;
		Visible = true;
	}
}
