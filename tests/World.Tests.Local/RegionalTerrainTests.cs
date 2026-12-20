using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class RegionalTerrainTests
{
	internal static void RestoresOnlyExistingStraits()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		var distance = LandMaskOps.HopsFrom(ball, i => i == 0);
		var coast = Array.ConvertAll(distance, d => d == 1 ? 50f : -800f);
		var closed = (float[])coast.Clone();
		MarinePassages.Reopen(ball, closed, coast, 0);
		Program.True(coast.SequenceEqual(closed), "原本独立的海域不应被打通");
		int strait = ball.CellNeighbors[0][0];
		closed[strait] = -12;
		MarinePassages.Reopen(ball, closed, coast, 0);
		Program.True(coast.SequenceEqual(closed), "应沿原有海峡恢复连通，保留其他岸格及海底");
	}

	internal static void ShelfMovesWithinMargin()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		const float sea = -38, scale = 10;
		var distance = LandMaskOps.HopsFrom(ball, i => i == 0);
		var heights = distance.Select(d => sea + scale * (d <= 14 ? 2f : -3f)).ToArray();
		int cliff = Array.IndexOf(distance, 14);
		int trench = Array.IndexOf(distance, 15);
		heights[cliff] = sea + 30 * scale;
		heights[trench] = sea - 30 * scale;
		var source = (float[])heights.Clone();
		var shaped = CoastalRelief.Shape(ball, 42, heights, sea, scale);
		var twice = CoastalRelief.Shape(ball, 42, heights.Select(h => 2 * h).ToArray(), 2 * sea, 2 * scale);
		Program.True(source.SequenceEqual(heights) && shaped[cliff] == heights[cliff] && shaped[trench] == heights[trench],
			"调整陆架不应改写来源、高岸或深海");
		bool emerged = false, drowned = false;
		for (int i = 0; i < heights.Length; i++)
		{
			Program.Near(twice[i], shaped[i] * 2, 0.001, "岸线按相对海面和基准米生成");
			if (heights[i] <= sea)
				Program.True(shaped[i] >= heights[i], "海岸偏移不能沿陆架挖出深沟");
			// H3 的实际边长随位置变化，取远离过渡带的内陆、远海格。
			if (distance[i] <= 6 || distance[i] >= 23)
				Program.True(heights[i] == shaped[i], "大陆腹地和远海不受岸坡修饰影响");
			if (shaped[i] > sea && heights[i] <= sea)
			{
				emerged = true;
				Program.True(ball.CellNeighbors[i].Any(j => shaped[j] > sea), "新出露的岸格不能是孤立单格");
			}
			drowned |= shaped[i] <= sea && heights[i] > sea;
		}
		Program.True(emerged && drowned, "同一陆架上应同时出现海湾和岬角");
	}

	internal static void SupportsSaddlesAndPreservesPeaks()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var distance = LandMaskOps.HopsFrom(ball, i => i == 0);
		const float sea = 30, scale = 10;
		var surface = distance.Select(d => sea + scale * (d switch
		{
			0 => 75f, 1 => 145f, 2 => 220f, < 8 => 24f, _ => -3f,
		})).ToArray();
		int dip = Array.IndexOf(distance, 5);
		surface[dip] = sea + scale * 6;
		var belt = distance.Select(d => d is 1 or 2 ? 150f : 0f).ToArray();
		var result = RegionalRelief.Shape(ball, surface, belt, sea, scale);
		var plain = RegionalRelief.Shape(ball, surface, new float[belt.Length], sea, scale);
		Program.True(result[0] > plain[0] && result[0] < result[ball.CellNeighbors[0][0]],
			"抬升山口后仍低于两侧山峰");
		Program.True(result[dip] > surface[dip] && result[dip] < sea + 24 * scale, "缓和局部洼地但保留凹陷");
		Program.True(result.Max() == surface.Max() && result.Where((_, i) => distance[i] >= 8)
			.SequenceEqual(surface.Where((_, i) => distance[i] >= 8)), "不叠高峰顶或改变海底");
	}
}
