using World.Application.MapViewing;
using World.Data;
using World.Logic;
using World.Render;
using World.Utils;

namespace World.Application.Components;

/// <summary>从已显示的模式快照提取当前格的主读数，保留可跨模式对照的地理摘要。</summary>
internal static class CellInfoCardController
{
	internal static MapSelectionContent DescribeSelection(PickedCell? picked, MapMode mode)
	{
		if (picked is not PickedCell cell) return null;

		var facts = mode?.Facts;
		int i = cell.Index;
		var environment = facts == null ? cell.Environment : facts.EnvironmentByCell[i];
		string elevation = CellInfoCardFormatter.Elevation(environment.Elevation);
		string terrain = CellInfoCardFormatter.Terrain(environment.Terrain);
		string biome = environment.Koppen is BiomeType type ? CellInfoCardFormatter.BiomeName(type) : null;
		string summary = CellInfoCardFormatter.Summary(cell,
			mode is ElevationMode ? null : elevation, mode is KoppenMode ? null : biome);
		string flow = RiverFlow(facts?.Rivers, i, mode?.SelectedMonth ?? 0);
		if (mode is not TerrainMode && flow.Length > 0) summary += $"\n{flow}";
		var content = new MapSelectionContent(cell.CellId, summary)
		{
			Heading = facts == null ? mode?.Name ?? "格子信息" : mode.DisplayName
		};

		if (mode is TerrainMode or KoppenMode)
		{
			string details = CellInfoCardFormatter.EnvironmentDetails(environment,
				facts?.WaterAccessByCell[i] ?? WaterAccess.None, facts?.Rules ?? EnvironmentRules.Viewing);
			if (mode is TerrainMode && flow.Length > 0) details += "\n" + flow;
			return content with { Primary = mode is TerrainMode ? terrain : biome ?? terrain, Details = details };
		}
		if (mode is ElevationMode) return content with { Primary = elevation, Details = terrain };
		if (facts == null) return content;
		return mode switch
		{
			EnvironmentLevelMode level => content with
			{
				Primary = level.LabelAt(i, level.SelectedMonth),
				Details = level.SelectedMonth == 0 ? terrain : $"全年    {level.LabelAt(i, 0)}"
			},
			WindMode wind => WindReading(content, wind, i),
			OceanCurrentMode => CurrentReading(content, facts, cell),
			_ => content
		};
	}

	static string RiverFlow(RiverNetwork rivers, int cell, int month)
	{
		if (rivers == null || !rivers.IsRiver[cell]) return "";
		string period = month == 0 ? "年均" : $"{month} 月平均";
		string kind = rivers.IsSeasonal(cell) ? "季节河 · " : "常年河 · ";
		return $"{kind}{period}流量    {rivers.DischargeM3s(cell, month):G4} m³/s";
	}

	static MapSelectionContent WindReading(MapSelectionContent content, WindMode mode, int i)
	{
		var wind = mode.Facts.Wind.Get(mode.SelectedKind);
		int month = mode.SelectedMonth;
		float speed = wind.SpeedAt(month, i);
		var vector = wind.VectorsAt(month)[i];
		string direction = vector.Length() > WindMode.DirectionThreshold
			? $"吹向    {FlowHeading(mode.Facts, i, vector)}"
			: speed > WindMode.DirectionThreshold ? "全年合成方向不明显" : "静风";
		return content with { Primary = $"相对风速  {speed:P1}", Details = direction };
	}

	static MapSelectionContent CurrentReading(MapSelectionContent content, WorldFacts facts, in PickedCell cell)
	{
		if (cell.IsLand) return content with { Primary = "陆地无洋流" };
		int i = cell.Index;
		float strength = facts.OceanCurrentStrength[i];
		if (strength <= 0) return content with { Primary = "无洋流" };
		float warmth = facts.OceanCurrentWarmth[i];
		string kind = warmth > 0 ? "暖流" : warmth < 0 ? "寒流" : "中性";
		var vector = facts.OceanCurrentDirection[i];
		string direction = vector.IsZeroApprox() ? "方向不明显" : FlowHeading(facts, i, vector);
		return content with { Primary = $"{kind}  ·  相对强度 {strength:P1}", Details = $"流向    {direction}" };
	}

	static string FlowHeading(WorldFacts facts, int cell, Godot.Vector3 direction)
		=> CellInfoCardFormatter.Heading(SpherePoint.At(facts.Ball.CellDirs[cell]).HeadingDegrees(direction));
}
