using System;
using System.Linq;
using World.Data;
using World.Render;

namespace World.Application.MapViewing;

/// <summary>沿用详情卡的读数顺序，按视距限制补充行数。展开内容仅供点击查看。</summary>
internal sealed record MapHoverContent(string Heading, string Primary, string Supplement)
{
	internal static MapHoverContent From(MapSelectionContent card, MapZoomLevel zoom)
	{
		if (card == null) return null;
		int limit = zoom switch { MapZoomLevel.Far => 0, MapZoomLevel.Medium => 1, _ => 3 };
		var lines = $"{card.Primary}\n{card.Details}\n{card.Summary}"
			.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		if (lines.Length == 0) return null;
		return new MapHoverContent(card.Heading, lines[0], string.Join("\n", lines.Skip(1).Take(limit)));
	}
}

/// <summary>只对停留足够久的格生成读数。切换视距只重排已有文本，显示快照变化时重新取值。</summary>
internal sealed class MapHoverPresenter
{
	const double DelaySeconds = 0.2;
	readonly Func<PickedCell?, MapMode, MapSelectionContent> _describe;
	ulong? _candidate;
	double _elapsed;
	MapMode _displayed;
	MapZoomLevel _zoom;
	MapSelectionContent _card;
	MapHoverContent _content;

	internal MapHoverPresenter(Func<PickedCell?, MapMode, MapSelectionContent> describe)
		=> _describe = describe ?? throw new ArgumentNullException(nameof(describe));

	internal MapHoverContent Update(double delta, PickedCell? hit, ulong? pinned, MapMode displayed, MapZoomLevel zoom)
	{
		if (hit is not PickedCell cell || cell.CellId == pinned || displayed == null)
		{
			Reset();
			return null;
		}
		if (_candidate != cell.CellId)
		{
			Reset();
			_candidate = cell.CellId;
			return null;
		}
		_elapsed += delta;
		if (_elapsed < DelaySeconds) return null;

		if (_displayed != displayed || _zoom != zoom)
		{
			if (_displayed != displayed) _card = _describe(cell, displayed);
			_displayed = displayed;
			_zoom = zoom;
			_content = MapHoverContent.From(_card, zoom);
		}
		return _content;
	}

	internal void Reset()
	{
		_candidate = null;
		_elapsed = 0;
		_displayed = null;
		_card = null;
		_content = null;
	}
}
