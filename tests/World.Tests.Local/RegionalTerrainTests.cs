using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class RegionalTerrainTests
{
	internal static void RidgeProfileVariesWithoutMovingTheSpine()
	{
		const int seed = 42;
		var spec = new TerrainSpec();
		var field = new RidgeRelief(seed, spec, 46);
		var spine = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_Ridge),
			spec.MountainRidgeWavelengthKm, 1);
		var branch = new SphericalFbmNoise(SeedDerivation.Derive(seed, SeedDerivation.Terrain_RidgeBranch),
			HighlandOps.BranchWavelengthKm, 1);
		int peaks = 0, broad = 0, narrow = 0;
		foreach (var point in new Ball(3, PlanetGeometry.ProductionRadius).CellDirs)
		{
			float axis = Math.Abs(spine.Sample(point));
			float shift = field.OffsetM(point, 90, 150);
			if (axis < 0.005f)
			{
				Program.True(shift > 36, "宽窄变化不应削掉主脊中心");
				peaks++;
			}
			// 同样偏离主脊，且避开支脊交叉处，观察肩部高度是否随地区变化。
			if (axis is < 0.115f or > 0.125f || Math.Abs(branch.Sample(point)) < 0.2f) continue;
			if (shift > 6) broad++;
			if (shift < -10) narrow++;
		}
		Program.True(peaks > 0 && broad > 0 && narrow > 0, "同一山脊带应有宽肩与窄脊");
	}

	internal static void RestoresOnlyExistingStraits()
	{
		var ball = new Ball(1, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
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
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		var heights = distance.Select(d => sea + scale * (d <= 14 ? 2f : -3f)).ToArray();
		int cliff = Array.IndexOf(distance, 14);
		int trench = Array.IndexOf(distance, 15);
		heights[cliff] = sea + 30 * scale;
		heights[trench] = sea - 30 * scale;
		var source = (float[])heights.Clone();
		var shaped = CoastalRelief.Shape(ball, 42, heights, sea, scale, ContinentLayout.Earthlike);
		var twice = CoastalRelief.Shape(ball, 42, heights.Select(h => 2 * h).ToArray(),
			2 * sea, 2 * scale, ContinentLayout.Earthlike);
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

	internal static void IslandPlainsStayOnShallowShelves()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		const float sea = -38, scale = 10;
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		var height = distance.Select(d => sea + scale * (d <= 14 ? 2f : -3f)).ToArray();
		int cliff = Array.IndexOf(distance, 14);
		int trench = Array.IndexOf(distance, 15);
		height[cliff] = sea + 15 * scale;
		height[trench] = sea - 15 * scale;
		var coast = CoastalRelief.Shape(ball, 42, height, sea, scale, ContinentLayout.Earthlike);
		var islands = CoastalRelief.Shape(ball, 42, height, sea, scale, ContinentLayout.Archipelago);
		Program.True(islands.Count(h => h > sea) > coast.Count(h => h > sea), "群岛应有更多浅滩出露");
		Program.True(islands[cliff] == coast[cliff] && islands[trench] == coast[trench],
			"展宽浅滩不能继续抬升陡岸和深槽");
		for (int i = 0; i < height.Length; i++)
		{
			if (distance[i] <= 6 || distance[i] >= 23)
				Program.True(islands[i] == coast[i], "岛内腹地和远海应保持原貌");
			if (islands[i] > sea && coast[i] <= sea)
				Program.True(ball.CellNeighbors[i].Any(j => islands[j] > sea), "出露的浅滩不能形成单格孤岛");
		}
	}

	internal static void InletsFollowLowCoastalPlains()
	{
		var ball = new Ball(3, PlanetGeometry.ProductionRadius);
		var hops = GridConnectivity.HopsFrom(ball, i => i == 0);
		var land = Array.ConvertAll(hops, d => d <= 15);
		var distance = DistanceFieldOps.BoundaryDistanceKm(ball, land, 800);
		const float sea = 33, scale = 20;
		var plain = Array.ConvertAll(land, onLand => sea + (onLand ? 0.5f : -3) * scale);
		var cliffs = Array.ConvertAll(land, onLand => sea + (onLand ? 20 : -3) * scale);
		var coast = CoastalRelief.Shape(ball, 42, plain, sea, scale, ContinentLayout.Earthlike);
		var high = CoastalRelief.Shape(ball, 42, cliffs, sea, scale, ContinentLayout.Earthlike);
		var islands = CoastalRelief.Shape(ball, 42, plain, sea, scale, ContinentLayout.Archipelago);
		bool inlet = false;
		for (int i = 0; i < hops.Length; i++)
		{
			if (!land[i] || distance[i] < 440) continue;
			Program.True(high[i] == cliffs[i] && islands[i] == plain[i], "区域海湾不能越过高岸或切入群岛腹地");
			if (distance[i] >= 680)
				Program.True(coast[i] == plain[i], "海湾不应深入远离海岸的平原");
			inlet |= coast[i] <= sea;
		}
		Program.True(inlet, "大陆低地应在原有湾岬之外形成更深的海湾");
	}

	internal static void RidgesRespectMountainExtentAndScale()
	{
		var terrain = new TerrainSpec();
		var ridges = new RidgeRelief(42, terrain, 46);
		var coarse = new RidgeRelief(42, terrain, 250);
		terrain.MountainRidgeFloor = 1;
		var disabled = new RidgeRelief(42, terrain, 46);
		float highest = 0, lowest = 0;
		foreach (var direction in new Ball(1, PlanetGeometry.ProductionRadius).CellDirs)
		{
			float shift = ridges.OffsetM(direction, 90, 150);
			highest = Math.Max(highest, shift);
			lowest = Math.Min(lowest, shift);
			Program.True(ridges.OffsetM(direction, 0, 150) == 0 && ridges.OffsetM(direction, 90, 12) == 0
				&& ridges.OffsetM(direction, 90, 390) == 0, "山带外、低地和极高峰不叠加支脊");
			Program.True(coarse.OffsetM(direction, 90, 150) == 0 && disabled.OffsetM(direction, 90, 150) == 0,
				"格距过大或关闭山脊调制时不应叠加脊谷");
		}
		Program.True(highest > 0 && lowest < 0, "山带内应同时形成凸起的山脊和脊间低谷");
	}

	internal static void SupportsSaddlesAndPreservesPeaks()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var distance = GridConnectivity.HopsFrom(ball, i => i == 0);
		const float sea = 30, scale = 10;
		var surface = distance.Select(d => sea + scale * (d switch
		{
			0 => 75f, 1 => 145f, 2 => 220f, < 8 => 24f, _ => -3f,
		})).ToArray();
		int dip = Array.IndexOf(distance, 5);
		surface[dip] = sea + scale * 6;
		var belt = distance.Select(d => d is 1 or 2 ? 150f : 0f).ToArray();
		var spec = new WorldSpec();
		spec.Terrain.SeaLevelM = sea;
		spec.Terrain.VerticalScale = scale;
		var empty = new float[belt.Length];
		var result = RegionalRelief.Shape(ball, surface, new HighlandOps.Field(belt, empty, empty), spec.Seed, spec.Terrain);
		var plain = RegionalRelief.Shape(ball, surface, new HighlandOps.Field(empty, empty, empty), spec.Seed, spec.Terrain);
		Program.True(result[0] > plain[0] && result[0] < result[ball.CellNeighbors[0][0]],
			"抬升山口后仍低于两侧山峰");
		Program.True(result[dip] > surface[dip] && result[dip] < sea + 24 * scale, "缓和局部洼地但保留凹陷");
		Program.True(result.Max() == surface.Max() && result.Where((_, i) => distance[i] >= 8)
			.SequenceEqual(surface.Where((_, i) => distance[i] >= 8)), "不叠高峰顶或改变海底");
	}
}
