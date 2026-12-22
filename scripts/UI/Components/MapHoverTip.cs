using Godot;
using World.Application.MapViewing;
using World.Data;
using World.Render;

namespace World.UI.Components;

/// <summary>在地图可交互区域跟随鼠标显示短提示，鼠标输入始终穿透提示框。</summary>
public partial class MapHoverTip : PanelContainer
{
	readonly record struct PickContext(Vector2 Pointer, Vector2 ViewSize, Transform3D Camera, Projection Projection, MapMode Mode);

	WorldPresentation _presentation;
	MapHoverPresenter _presenter;
	Label _heading;
	Label _primary;
	Label _supplement;
	bool _outsideWindow;
	PickContext? _lastPick;
	PickedCell? _hit;
	MapHoverContent _shown;

	public override void _Ready()
	{
		_heading = GetNode<Label>("%Heading");
		_primary = GetNode<Label>("%Primary");
		_supplement = GetNode<Label>("%Supplement");
		SetProcess(false);
	}

	internal void Bind(WorldPresentation presentation, MapHoverPresenter presenter)
	{
		_presentation = presentation;
		_presenter = presenter;
		SetProcess(true);
	}

	public override void _Notification(int what)
	{
		if (what == NotificationWMMouseEnter) _outsideWindow = false;
		if (what == NotificationWMMouseExit)
		{
			_outsideWindow = true;
			Dismiss();
		}
	}

	public override void _Process(double delta)
	{
		var selection = _presentation.Selection;
		var viewport = GetViewport();
		var pointer = viewport.GetMousePosition();
		var bounds = viewport.GetVisibleRect();
		if (!selection.InputEnabled || _outsideWindow || !bounds.HasPoint(pointer) || !GetWindow().HasFocus()
			|| Input.GetMouseButtonMask() != 0 || viewport.GuiGetHoveredControl() != null
			|| selection.PickingCamera is not Camera3D camera)
		{
			Dismiss();
			return;
		}

		// 镜头可以在指针静止时旋转或缩放。视图稳定后不再重复拾取。
		var mode = _presentation.DisplayedMode.Current;
		var context = new PickContext(pointer, bounds.Size, camera.GetCameraTransform(), camera.GetCameraProjection(), mode);
		if (_lastPick != context)
		{
			_hit = selection.CellAt(pointer);
			_lastPick = context;
		}
		var content = _presenter.Update(delta, _hit, selection.SelectedCellId, mode, _presentation.Zoom.Current);
		Display(content, pointer, bounds);
	}

	void Display(MapHoverContent content, Vector2 pointer, Rect2 bounds)
	{
		if (_shown != content)
		{
			_shown = content;
			Visible = content != null;
			if (content == null) return;
			_heading.Text = content.Heading;
			_primary.Text = content.Primary;
			_supplement.Text = content.Supplement;
			_supplement.Visible = content.Supplement.Length > 0;
		}
		if (content == null) return;
		var inset = bounds.Grow(-10);
		var size = GetCombinedMinimumSize();
		var offset = new Vector2(18, 22);
		var corner = pointer + offset;
		if (corner.X + size.X > inset.End.X) corner.X = pointer.X - size.X - offset.X;
		if (corner.Y + size.Y > inset.End.Y) corner.Y = pointer.Y - size.Y - offset.Y;
		Size = size;
		Position = corner.Clamp(inset.Position, (inset.End - size).Max(inset.Position)).Round();
	}

	internal void Dismiss()
	{
		if (!_lastPick.HasValue) return;
		_lastPick = null;
		_hit = null;
		_shown = null;
		_presenter.Reset();
		Hide();
	}

	internal void Unbind()
	{
		SetProcess(false);
		Dismiss();
		_presentation = null;
		_presenter = null;
	}

	public override void _ExitTree() => Unbind();
}
