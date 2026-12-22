using System;
using System.IO;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

/// <summary>只在正式成图后取样。按球面格统计区域海岸长度和连续双侧陡降的山脊。</summary>
internal static class TerrainFormMetrics
{
	internal const string Columns = "regionalCoastKm,highMountainKm2,crestKm2,connectedCrestKm2";

	internal static string Measure(Ball ball, float[] height, float sea)
	{
		var area = ball.ExactCellAreasKm2;
		var crest = new bool[height.Length];
		double high = 0, crests = 0, connected = 0;
		for (int i = 0; i < height.Length; i++)
		{
			if (height[i] - sea < 1800) continue;
			high += area[i];
			if (!HasOpposingSlopes(ball, height, i)) continue;
			crest[i] = true;
			crests += area[i];
		}
		foreach (var chain in new TerrainRegions(ball).Components(crest))
		{
			if (chain.Length < 6) continue;
			foreach (int i in chain) connected += area[i];
		}
		double coast = RegionalCoastKm(ball, height, sea);
		return FormattableString.Invariant($"{coast:F0},{high:F0},{crests:F0},{connected:F0}");
	}

	// 先平滑二值海陆场，再按边长累计横跨格边的变化量，使单格锯齿和碎岛贡献衰减。
	static double RegionalCoastKm(Ball ball, float[] height, float sea)
	{
		var land = Array.ConvertAll(height, h => h > sea ? 1f : 0f);
		FieldBlurOps.Blur(ball, land, FieldBlurOps.NeighborMeanWeight, 12);
		var area = ball.ExactCellAreasKm2;
		double length = 0;
		for (int i = 0; i < land.Length; i++)
		foreach (int j in ball.CellNeighbors[i])
		{
			if (j <= i || land[i] == land[j]) continue;
			double edgeKm = (area[i] + area[j]) / (3 * SpatialScale.DistanceKm(ball.CellDirs[i], ball.CellDirs[j]));
			length += edgeKm * Math.Abs(land[i] - land[j]);
		}
		return length;
	}

	// 不依赖 H3 邻居排列顺序。两边夹角至少 150°，落差均达到 150 m。
	static bool HasOpposingSlopes(Ball ball, float[] height, int cell)
	{
		var neighbors = ball.CellNeighbors[cell];
		var p = ball.CellDirs[cell];
		for (int a = 0; a < neighbors.Length; a++)
		{
			int i = neighbors[a];
			if (height[cell] - height[i] < 150) continue;
			var left = (ball.CellDirs[i] - p).Normalized();
			for (int b = a + 1; b < neighbors.Length; b++)
			{
				int j = neighbors[b];
				if (height[cell] - height[j] < 150) continue;
				if (left.Dot((ball.CellDirs[j] - p).Normalized()) <= -0.8660254f) return true;
			}
		}
		return false;
	}

	internal static void WriteRelief(string path, WorldFacts facts, int[] pixels)
	{
		using var output = new BinaryWriter(File.Open(path, FileMode.CreateNew));
		foreach (int cell in pixels)
		{
			float elevation = MathF.Round(facts.HeightM[cell] - facts.SeaLevelM);
			output.Write((short)Math.Clamp(elevation, facts.FinalLand[cell] ? 1 : short.MinValue, short.MaxValue));
		}
	}
}
