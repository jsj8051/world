using Godot;

namespace World.Utils;

/// <summary>一次指针手势的意图。`None` = 与手势无关（如滚轮、非左键）。</summary>
public enum PointerIntent
{
	None,
	/// <summary>按下与抬起之间位移 ≤ 阈值 ⇒ 点选。</summary>
	Click,
	/// <summary>左键按下期间的移动，或位移超阈值后的抬起 ⇒ 拖拽。</summary>
	Drag,
}

/// <summary>
/// 指针手势判定（普通类，非 Node）：把「这一下左键算点击还是拖拽」收成一处判据。
/// 每个消费者各持一个实例：Godot 把事件投递给每个覆写了 <c>_UnhandledInput</c> 的节点，
/// 消费者同时收到同一批事件 ⇒ 按下状态不能共享，判据必须共享。
/// 只用 Godot 的类型与结构（<c>Vector2</c> / <c>InputEvent</c>），不碰 <c>GD.*</c> 等运行期调用
/// —— 那在无宿主的单测进程里是崩溃。
/// </summary>
public sealed class PointerGesture
{
	/// <summary>点选容差（px）：按下到抬起的位移不超过它才算点选，否则算拖拽。唯一定义处。</summary>
	public const float ClickSlopPx = 6f;

	readonly float _clickSlopPx;
	Vector2 _pressPos;
	bool _pressed;

	/// <param name="clickSlopPx">点选容差（px）；不传则用 <see cref="ClickSlopPx"/>。</param>
	public PointerGesture(float clickSlopPx = ClickSlopPx) => _clickSlopPx = clickSlopPx;

	/// <summary>判读一个输入事件：左键按下记位，左键移动或抬起时给出意图。
	/// 「左键现在是否仍按着」从事件自己携带的状态读（<c>InputEventMouseButton.Pressed</c>），
	/// 不受其它手势干扰。</summary>
	/// <param name="at">意图发生处的位置（<c>None</c> 时无意义）。</param>
	public PointerIntent Feed(InputEvent e, out Vector2 at)
	{
		at = default;
		switch (e)
		{
			case InputEventMouseButton { ButtonIndex: MouseButton.Left } mb:
				if (mb.Pressed)
				{
					_pressed = true;
					_pressPos = mb.Position;
					return PointerIntent.None;      // 按下本身不是手势完成
				}
				if (!_pressed) return PointerIntent.None;   // 没经过我们记的按下（如从外部开始）⇒ 不认
				_pressed = false;
				at = mb.Position;
				return IsClick(_pressPos, mb.Position, _clickSlopPx) ? PointerIntent.Click : PointerIntent.Drag;

			case InputEventMouseMotion when _pressed:
				at = ((InputEventMouseMotion)e).Position;
				return PointerIntent.Drag;

			default:
				return PointerIntent.None;
		}
	}

	/// <summary>点选判据（纯函数，可独立单测）：按下到抬起的位移是否在容差内。</summary>
	public static bool IsClick(Vector2 pressPos, Vector2 releasePos, float clickSlopPx = ClickSlopPx)
		=> pressPos.DistanceTo(releasePos) <= clickSlopPx;
}
