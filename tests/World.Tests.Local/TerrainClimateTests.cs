using System;
using System.Linq;
using Godot;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Tests;

internal static class TerrainClimateTests
{
	internal static void EachSourceRetainsItsVolume()
	{
		var points = new[] { Vector3.Right, (Vector3.Right + Vector3.Up).Normalized(), Vector3.Up };
		var transfer = new ConservativeSphericalTransfer(points, new double[] { 1, 2, 3 },
			new[] { Vector3.Right, Vector3.Up }, new[] { new[] { 1 }, new[] { 0 } }, new[] { 0, 0, 1 }, 1.1);
		var standard = new double[3];
		var weighted = new double[3];
		var normalization = new double[2];
		foreach (var coarse in new[] { new double[] { 10, 0 }, new double[] { 0, 7 } })
		{
			transfer.Expand(coarse, standard);
			transfer.ExpandWeighted(coarse, new float[] { 3, 3, 3 }, weighted, normalization);
			for (int i = 0; i < 3; i++) Program.Near(weighted[i], standard[i], 1e-12, "常量偏好保持原回分");
			transfer.ExpandWeighted(coarse, new float[] { 1, 4, 1 }, weighted, normalization);
			Program.Near(coarse.Sum(), weighted.Sum(), 1e-12, "每个水汽来源均应守恒");
			Program.True(weighted[1] > standard[1] && weighted[coarse[0] == 0 ? 0 : 2] == 0,
				"偏好只在覆盖范围内重新分配");
			Program.Throws(() => transfer.ExpandWeighted(coarse, new float[] { 1, 0, 1 }, weighted, normalization),
				"未定义的回分偏好必须被拒绝");
		}
	}

	internal static void WindReversalSwitchesWetSlope()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		int n = ball.CellIds.Length;
		var height = ball.Geo.LngDeg.Select(lon => 100f + Math.Max(0, 3000 - 380 * Math.Abs(lon))).ToArray();
		var rain = Enumerable.Repeat(75f, n).ToArray();
		var east = ball.CellDirs.Select(p => p.Cross(Vector3.Up).Normalized()).ToArray();
		var west = Array.ConvertAll(east, v => -v);
		var model = new OrographicCondensation(ball, height, 0, 0.5f);
		var calm = model.BuildMonth(new Vector3[n], rain, default);
		Program.True(calm.All(w => w == 1) && new OrographicCondensation(ball, height, 0, 0)
			.BuildMonth(east, rain, default).All(w => w == 1), "静风或关闭地形增益时没有坡向偏好");
		var area = ball.ExactCellAreasKm2.ToArray();
		var grid = ClimateGrid.FromArrays(ball.CellDirs, ball.CellNeighbors, Enumerable.Repeat(true, n).ToArray(),
			height, SphericalFbmNoise.WorldRadiusKm, SpatialScale.Of(ball).NeighborCenterKm);
		var transport = new SphericalMoistureTransport(ball, area, CoarseLayer.Identity(grid));
		var work = transport.CreateWorkspace();
		var plans = transport.PreparePlans(new[] { east, west }, default);
		for (int m = 0; m < 2; m++)
		{
			var weights = model.BuildMonth(m == 0 ? east : west, rain, default);
			transport.Move(plans[m], area, 1, work, default, weights);
			Program.Near(work.Carried.Sum(), area.Sum(), 1e-4, "地形与风只能搬运现有水汽");
			double incoming = 0, outgoing = 0, incomingArea = 0, outgoingArea = 0;
			for (int i = 0; i < n; i++)
			{
				float longitude = ball.Geo.LngDeg[i];
				if (Math.Abs(ball.Geo.LatDeg[i]) > 25 || Math.Abs(longitude) is < 2 or > 7) continue;
				if ((longitude < 0) == (m == 0)) { incoming += work.Carried[i]; incomingArea += area[i]; }
				else { outgoing += work.Carried[i]; outgoingArea += area[i]; }
			}
			Program.True(incoming / incomingArea > outgoing / outgoingArea, "反转风向后湿侧应随之互换");
			transport.Move(plans[m], new double[n], 1, work, default, weights);
			Program.True(work.Carried.All(v => v == 0), "无水汽时再强的地形增益也不能造水");
		}
	}

	internal static void SameTerrainProducesConsistentClimate()
	{
		var ball = new Ball(2, PlanetGeometry.ProductionRadius);
		var spec = new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 };
		var original = new ClimateSpec();
		spec.Climate.CopyTo(original);
		var baseline = StaticWorldGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional).Facts;
		WorldFacts Generate() => StaticWorldGenerator.Generate(ball, spec, style: StaticTerrainStyle.Regional,
			climateStyle: StaticClimateStyle.TerrainDriven).Facts;
		var first = Generate();
		var second = Generate();
		Program.True(first.HeightM.SequenceEqual(baseline.HeightM) && first.Rivers.Downstream.SequenceEqual(baseline.Rivers.Downstream)
			&& !first.PrecipitationMm.SequenceEqual(baseline.PrecipitationMm), "同一地表和流向可以承载不同的气候");
		Program.True(spec.Climate.MeridionalHeatDiffusivity == original.MeridionalHeatDiffusivity
			&& spec.Climate.WetCoolingCPerMm == original.WetCoolingCPerMm, "生成器不能改写调用方气候配置");
		Program.True(first.PrecipitationMonthlyMm.SelectMany(x => x).SequenceEqual(second.PrecipitationMonthlyMm.SelectMany(x => x))
			&& first.TemperatureMonthlyC.SelectMany(x => x).SequenceEqual(second.TemperatureMonthlyC.SelectMany(x => x))
			&& first.BiomeByCell.SequenceEqual(second.BiomeByCell)
			&& first.Rivers.MonthlyDischargeM3s.SelectMany(x => x).SequenceEqual(second.Rivers.MonthlyDischargeM3s.SelectMany(x => x)),
			"相同输入应复现所有月份的气候、流量和群系");
		StaticWaterTests.CheckWater(first);
		for (int i = 0; i < ball.CellIds.Length; i++)
		{
			Program.Near(first.PrecipitationMm[i], first.PrecipitationMonthlyMm.Sum(row => (double)row[i]), 0.01, "年降水必须来自十二个月");
			Program.Near(first.DryMonthMm[i], first.PrecipitationMonthlyMm.Min(row => row[i]), 0, "最干月来自实际降雨");
		}
	}
}
