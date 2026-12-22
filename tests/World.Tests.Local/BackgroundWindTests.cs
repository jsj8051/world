using System;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

internal static class BackgroundWindTests
{
	internal static void WeakWindReducesExposure()
	{
		var calm = new BackgroundWind(Vector3.Right, 0, 0);
		var slow = new BackgroundWind(Vector3.Right, 0, 0.1f);
		var fast = new BackgroundWind(Vector3.Right, 0, 2);
		Program.True(calm.ForRainShadow() == Vector3.Zero, "赤道静风不产生地形雨影");
		Program.Near(slow.ForRainShadow().Length(), 0.1, 1e-6, "弱风不能被放大成单位风");
		Program.Near(fast.ForRainShadow().Length(), 1, 1e-6, "强风不放大原有坡面权重");

		foreach (int hemisphere in new[] { 1, -1 })
		{
			var direction = new Vector3(MathF.Sqrt(0.5f), hemisphere * MathF.Sqrt(0.5f), 0);
			var north = TangentField.NorthTangent(direction);
			var wind = new BackgroundWind(direction, 45 * hemisphere, 1);
			var reverse = new BackgroundWind(direction, 45 * hemisphere, -1);
			Program.True(wind.ForRainShadow().Dot(north) * hemisphere > 0
				&& reverse.ForRainShadow().Dot(north) * hemisphere > 0, "中纬度背景风保留向极分量");
			Program.True(wind.ForRainShadow().Dot(wind.East) > 0 && reverse.ForRainShadow().Dot(wind.East) < 0,
				"反向自转应反转东西分量");
		}
	}

	internal static void RidgeRainFollowsLowWind()
	{
		// 正中为南北向山脊。零倾角使每月低空风都等于未偏移的背景风。
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var heights = new float[ball.CellIds.Length];
		var regions = new TerrainRegion[heights.Length];
		for (int i = 0; i < heights.Length; i++)
		{
			float longitude = Math.Abs(ball.Geo.LngDeg[i]);
			if (longitude > 75) continue;
			bool ridge = longitude <= 3;
			heights[i] = ridge ? 3500 : 100;
			regions[i] = ridge ? new(Landform.MountainRange, ElevationLevel.VeryHigh)
				: new(Landform.Plain, ElevationLevel.Lowland);
		}
		var terrain = new ClassifiedTerrain(TerrainFacts.FromHeight(ball, heights, 0), regions);
		foreach (bool prograde in new[] { true, false })
		{
			var spec = new ClimateSpec { ObliquityDeg = 0, MonsoonStrength = 0, Prograde = prograde };
			ClimateResult Calculate() => ClimateResult.Calculate(terrain, ClimateModels.Default.Bind(new("regional"), spec, 42), default);
			var (cells, geography) = Calculate();
			var circulation = ClimateAlgorithms.BindCirculation(new("regional"))(geography, cells);
			spec.RainShadowStrength = 0;
			var control = Calculate().Facts;
			var winds = circulation.Wind.Low.VectorsAt(1);
			int wetter = 0, drier = 0;
			for (int i = 0; i < cells.Count; i++)
			{
				if (regions[i].Form != Landform.Plain) continue;
				int delta = (int)cells[i].Rainfall - (int)control[i].Rainfall;
				if (delta == 0) continue;
				var uphill = Vector3.Zero;
				foreach (int j in ball.CellNeighbors[i])
					if (regions[j].Form == Landform.MountainRange)
						uphill += (ball.CellDirs[j] - ball.CellDirs[i]).Normalized();
				Program.True(delta * winds[i].Dot(uphill) > 0, $"格 {i} 应迎风增湿，背风减湿");
				if (delta > 0) wetter++;
				else drier++;
			}
			Program.True(wetter > 0 && drier > 0, "两种自转方向都应产生迎风和背风坡");
		}
	}
}
