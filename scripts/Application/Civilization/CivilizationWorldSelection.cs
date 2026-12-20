using System;

namespace World.Application.Civilization;

/// <summary>文明演化选择的地理地图：相对游戏根目录的存档路径与展示标题，不持有场景或事实。</summary>
internal sealed record CivilizationWorldSelection(string FilePath, string Title)
{
	internal static CivilizationWorldSelection Create(string filePath, string title)
	{
		if (string.IsNullOrWhiteSpace(filePath))
			throw new ArgumentException("地图路径不能为空。", nameof(filePath));
		string displayTitle = string.IsNullOrWhiteSpace(title) ? filePath : title;
		return new CivilizationWorldSelection(filePath, displayTitle);
	}
}
