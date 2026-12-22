using Godot;
using World.Render;

namespace World.UI.Components;

/// <summary>直接采样地图的物理量程。离散图例绘制色块或带深色衬底的流线符号。</summary>
internal sealed partial class MapLegendView : Control
{
	static readonly Color Ink = new("49361f");
	static readonly Color Outline = new("9a845c");
	static readonly Color FlowBackground = new("17334a");
	MapLegend _legend;
	ScalarScale _scale;
	ImageTexture _ramp;

	public override void _ExitTree()
	{
		_ramp?.Dispose();
		_ramp = null;
		_scale = null;
	}

	// 复用连续表面的海陆两行调色板。灰度表面由着色器直接计算，图例首次使用时才采样。
	void SetScale(ScalarScale scale)
	{
		if (ReferenceEquals(_scale, scale)) return;
		var data = scale.Palette ?? scale.BuildPalette();
		using var image = Image.CreateFromData(data.Width, data.Height, false, Image.Format.Rgba8, data.Pixels);
		if (_ramp == null) _ramp = ImageTexture.CreateFromImage(image);
		else _ramp.Update(image);
		_scale = scale;
	}

	internal void Display(MapLegend legend)
	{
		if (legend is ScaleLegend scale) SetScale(scale.Scale);
		_legend = legend;
		Visible = legend != null;
		CustomMinimumSize = new Vector2(0, legend switch
		{
			ScaleLegend { SplitLandSea: true } => 68,
			ScaleLegend => 51,
			_ => 36
		});
		QueueRedraw();
	}

	public override void _Draw()
	{
		switch (_legend)
		{
			case ScaleLegend scale: DrawScale(scale); break;
			case SymbolLegend symbols: DrawKeys(symbols); break;
		}
	}

	void DrawScale(ScaleLegend legend)
	{
		const float left = 62;
		float width = Mathf.Floor(Size.X - left - 76);
		if (width <= 0) return;
		if (legend.SplitLandSea)
		{
			Text("陆地", 0, 15, 52);
			Text("海洋", 0, 36, 52);
			Band(4, 13, true);
			Band(25, 13, false);
		}
		else
		{
			Text(legend.Quantity, 0, 19, 52);
			Band(4, 18, false);
		}
		Text(legend.Unit, left + width + 7, legend.SplitLandSea ? 26 : 19, 69);
		float bottom = legend.SplitLandSea ? 40 : 24;
		for (int i = 0; i <= 4; i++)
		{
			float t = i / 4f;
			float x = left + Mathf.Round(t * width);
			DrawLine(new Vector2(x, bottom), new Vector2(x, bottom + 4), Outline);
			float value = float.Lerp(legend.Scale.Minimum, legend.Scale.Maximum, t);
			Text(value.ToString("0.##"), x - 40, bottom + 21, 80);
		}

		void Band(float y, float height, bool masked)
		{
			var bounds = new Rect2(left, y, width, height);
			DrawRect(bounds.Grow(1), Outline);
			DrawTextureRectRegion(_ramp, bounds, new Rect2(0, masked ? 1 : 0, _ramp.GetWidth(), 1));
		}
	}

	void Text(string label, float x, float baseline, float width)
		=> DrawString(GetThemeDefaultFont(), new Vector2(x, baseline), label, HorizontalAlignment.Center, width, 15, Ink);

	void DrawKeys(SymbolLegend legend)
	{
		if (legend.Keys.Count == 0) return;
		float stride = Mathf.Min(150, Size.X / legend.Keys.Count);
		float x = (Size.X - stride * legend.Keys.Count) / 2;
		foreach (var key in legend.Keys)
		{
			float symbol = key.Mark == LegendMark.Area ? 20 : 46;
			float textWidth = GetThemeDefaultFont().GetStringSize(key.Label, fontSize: 16).X;
			float start = Mathf.Round(x + (stride - textWidth - symbol - 9) / 2);
			if (key.Mark == LegendMark.Area)
			{
				var box = new Rect2(start, 10, symbol, 16);
				DrawRect(box.Grow(1), Outline);
				DrawRect(box, key.Color);
			}
			else DrawFlow(key, start, symbol);
			DrawString(GetThemeDefaultFont(), new Vector2(start + symbol + 9, 24), key.Label,
				HorizontalAlignment.Left, -1, 16, Ink);
			x += stride;
		}
	}

	void DrawFlow(LegendKey key, float x, float width)
	{
		DrawRect(new Rect2(x, 5, width, 26), FlowBackground);
		var end = new Vector2(x + width - 7, 18);
		int rows = key.Mark == LegendMark.DenseFlow ? 3 : 1;
		for (int i = 0; i < rows; i++)
		{
			float y = 18 + (i - rows / 2) * 6;
			DrawLine(new Vector2(x + 6, y), new Vector2(end.X, y), key.Color, 2, true);
		}
		if (key.Mark == LegendMark.Arrow)
			DrawColoredPolygon([end + Vector2.Right * 2, end + new Vector2(-8, -5), end + new Vector2(-8, 5)], key.Color);
	}
}
