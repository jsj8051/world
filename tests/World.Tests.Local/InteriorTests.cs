using System;
using System.Linq;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class InteriorTests
{
	internal static void PlainsAndFoothillsKeepDistinctRelief()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		const float sea = -60;
		var terminals = new bool[ball.CellDirs.Length];
		int upper = ball.CellNeighbors[0][0];
		float Shape(float center, float rise, float drop)
		{
			var height = Enumerable.Repeat(sea + center - drop, ball.CellDirs.Length).ToArray();
			height[0] = sea + center;
			height[upper] = height[0] + rise;
			InteriorRelief.Shape(ball, height, sea, terminals);
			return height[0] - sea;
		}
		Program.True(Shape(150, 45, 60) is > 90 and < 150 && Shape(450, 45, 60) is > 450 and < 495,
			"平原收缓起伏，山前低丘保留凸起");
		Program.True(Shape(450, 80, 290) is > 160 and < 450 && Shape(1400, 80, 290) == 1400,
			"山前陡坡适当收缓，高山不变");
		Program.True(Shape(30, 100, 40) == 30 && Shape(300, 80, -40) == 300, "保护海岸和已有洼地");
		terminals[upper] = true;
		Program.True(Shape(150, 45, 60) == 150, "盆底周围的缓岸由盆地生成步骤决定");
	}

	internal static void SmoothingPreservesDownhillEdges()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var random = new Random(42);
		var source = ball.CellDirs.Select(_ => 220 + 360 * random.NextSingle()).ToArray();
		for (int i = 0; i < source.Length; i += 13)
			source[i] = MathF.BitIncrement(source[ball.CellNeighbors[i][0]]);
		var result = (float[])source.Clone();
		InteriorRelief.Shape(ball, result, 0, new bool[source.Length]);
		for (int i = 0; i < source.Length; i++)
		foreach (int j in ball.CellNeighbors[i])
			Program.True(source[i].CompareTo(source[j]) == result[i].CompareTo(result[j]),
				"相邻两侧同时收坡也不能抹平或翻转下坡出口");
	}
}
