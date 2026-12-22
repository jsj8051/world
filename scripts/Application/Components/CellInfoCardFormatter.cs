using System;
using System.Text;
using World.Data;
using World.Logic;

namespace World.Application.Components;

/// <summary>格式化点选快照。已在主读数显示的内容不在摘要中重复。</summary>
internal static class CellInfoCardFormatter
{
	static readonly string[] Headings = { "北", "东北", "东", "东南", "南", "西南", "西", "西北" };

	static readonly string[] TerrainNames = ["海洋", "平原", "丘陵", "山地", "高原", "盆地", "山脉", "湖泊"];
	static readonly string[] ElevationNames = ["海洋", "低地", "低海拔", "中海拔", "高海拔", "极高海拔"];
	static readonly string[] HeatNames = ["极寒", "寒冷", "凉爽", "温和", "温暖", "炎热", "极热"];
	static readonly string[] RainNames = ["极少", "稀少", "偏少", "适中", "充沛", "丰沛", "极多"];
	static readonly string[] SeasonNames = ["终年稳定", "季节分明", "冬夏悬殊"];
	static readonly string[] WetNames = ["全年均匀", "夏季多雨", "夏雨冬干", "冬雨夏干"];
	static readonly string[] SoilNames = ["贫瘠", "较贫瘠", "普通", "肥沃", "极肥沃"];
	static readonly string[] WaterNames = ["匮乏", "有限", "一般", "丰富", "极丰富"];

	internal static string Elevation(ElevationLevel level) => ElevationNames[(int)level];
	internal static string Terrain(Landform form) => TerrainNames[(int)form];
	internal static string EnvironmentDetails(CellEnvironment cell, WaterAccess access, EnvironmentRules rules)
	{
		string climate = $"{HeatNames[(int)cell.Temperature]}  ·  降水{RainNames[(int)cell.Rainfall]}";
		if (cell.Koppen == null) return climate;
		return climate + $"\n{SeasonNames[(int)cell.Seasons]}  ·  {WetNames[(int)cell.WetSeason]}"
			+ $"\n土壤{SoilNames[(int)rules.Soil(cell)]}  ·  水源{WaterNames[(int)rules.FreshWater(cell, access)]}";
	}

	internal static string Summary(in PickedCell cell, string elevation, string biome)
	{
		string lat = $"{Math.Abs(cell.LatDeg):F1}°{(cell.LatDeg >= 0f ? "N" : "S")}";
		string lng = $"{Math.Abs(cell.LngDeg):F1}°{(cell.LngDeg >= 0f ? "E" : "W")}";
		var summary = new StringBuilder();
		if (elevation != null) summary.Append($"海拔    {elevation}\n");
		if (biome != null) summary.Append($"气候    {biome}\n");
		summary.Append($"海陆    {(cell.IsLand ? "陆地" : "海洋")}（陆占比 {cell.LandFraction:P0}）\n");
		summary.Append($"离海    {cell.DistToCoast} 格      离岸 {cell.DistToLand} 格\n");
		return summary.Append($"坐标    {lat}, {lng}").ToString();
	}

	internal static string Heading(double degrees)
		=> $"{Headings[(int)((degrees + 22.5) / 45) % Headings.Length]}（{Math.Round(degrees) % 360:0}°）";

	internal static string BiomeName(BiomeType biome) => biome switch
	{
		BiomeType.IceCap => "EF  冰原",
		BiomeType.Tundra => "ET  苔原",
		BiomeType.TropicalRainforest => "Af  热带雨林",
		BiomeType.TropicalMonsoon => "Am  热带季风林",
		BiomeType.TropicalSavanna => "Aw  热带稀树草原",
		BiomeType.HotDesert => "BWh  热沙漠",
		BiomeType.ColdDesertKoppen => "BWk  冷沙漠",
		BiomeType.HotSteppe => "BSh  热半干旱草原",
		BiomeType.ColdSteppe => "BSk  冷半干旱草原",
		BiomeType.HumidSubtropical => "Cfa  湿润亚热带",
		BiomeType.Oceanic => "Cfb  海洋性温带",
		BiomeType.MonsoonSubtropical => "Cwa  冬干亚热带",
		BiomeType.MediterraneanHot => "Csa  热夏地中海",
		BiomeType.MediterraneanCool => "Csb  凉夏地中海",
		BiomeType.ContinentalHot => "Dfa  热夏湿润大陆",
		BiomeType.ContinentalWarm => "Dfb  暖夏湿润大陆",
		BiomeType.Subarctic => "Dfc  亚寒带针叶林",
		BiomeType.ContinentalDry => "Dwa  冬干大陆",
		_ => throw new ArgumentOutOfRangeException(nameof(biome)),
	};
}
