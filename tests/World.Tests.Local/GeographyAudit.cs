using System;
using System.Linq;
using World.Application.Generation;
using World.Application.Loading;
using World.Data;
using World.Data.Generation;
using World.Infrastructure.Generation;
using World.Logic;

namespace World.Tests;

/// <summary>在同一种子下只关闭地形雨影，核对地形、分级降水、低空风和河网之间的关系。</summary>
internal static class GeographyAudit
{
	internal static void Run(bool validation)
	{
		Console.WriteLine("layout,seed,land,levelDiff,levelDiff2Plus,changedRain,clearSlopeWind,opposite," +
			"riverCells,riverMaskChanges,closedOutlets,largeClosedOutlets,basins,areaDifferences,maxAreaDeltaKm2");
		// 四种布局各取质量评估原组或复核组的第一个种子。
		foreach (var (layout, originalSeed, validationSeed) in new[]
		{
			(ContinentLayout.Earthlike, 42, 501101), (ContinentLayout.Pangea, 7, 501201),
			(ContinentLayout.Archipelago, 123, 501301), (ContinentLayout.ManyContinents, 88, 501401)
		})
		{
			int seed = validation ? validationSeed : originalSeed;
			var config = new GenerationConfig { Layout = layout, Seed = seed };
			var spec = GenerationConfigMapper.CreateWorldSpec(config, WorldPreset.Load());
			Program.True(spec.Climate.RainShadowStrength > 0, "基准地图必须启用地形雨影");
			var baseline = Generate(spec);
			var control = spec.Copy();
			control.Climate.RainShadowStrength = 0;
			var withoutShadow = Generate(control);
			Program.True(baseline.Ball.CellIds.SequenceEqual(withoutShadow.Ball.CellIds)
				&& baseline.HeightM.SequenceEqual(withoutShadow.HeightM)
				&& baseline.Rivers.Downstream.SequenceEqual(withoutShadow.Rivers.Downstream),
				$"{layout} {seed} 关闭雨影后格序、地表和下游链应保持一致");
			Console.WriteLine($"{layout},{seed},{ElevationCounts(baseline)},{RainCounts(baseline, withoutShadow)}," +
				$"{RiverCounts(baseline, withoutShadow)},{BasinAreas(baseline)}");
		}
	}

	static WorldFacts Generate(WorldSpec spec) =>
		new WorldGenerationJob().Run(spec, WorldGenerationPresets.Production, default).Source.Facts;

	// 区域等级允许与局部河床不同。统计差异用于定位样本，不作错误判定。
	static string ElevationCounts(WorldFacts world)
	{
		int land = 0, changed = 0, large = 0;
		for (int i = 0; i < world.HeightM.Length; i++)
		{
			if (!world.FinalLand[i]) continue;
			land++;
			var local = World.Logic.TerrainRegions.Level(world.HeightM[i] - world.SeaLevelM);
			int difference = Math.Abs((int)local - (int)world.EnvironmentByCell[i].Elevation);
			if (difference > 0) changed++;
			if (difference >= 2) large++;
		}
		return $"{land},{changed},{large}";
	}

	static string RainCounts(WorldFacts world, WorldFacts withoutShadow)
	{
		var cells = world.EnvironmentByCell;
		var wind = world.Wind.Low.Annual;
		var dirs = world.Ball.CellDirs;
		int changed = 0, clear = 0, opposite = 0;
		for (int i = 0; i < cells.Count; i++)
		{
			if (!world.FinalLand[i]) continue;
			int delta = (int)cells[i].Rainfall - (int)withoutShadow.EnvironmentByCell[i].Rainfall;
			if (delta == 0) continue;
			changed++;
			// 沿年均低空风投影一环地势。排除弱风、平地和近乎平行于等高线的风。
			var gradient = Godot.Vector3.Zero;
			foreach (int j in world.Ball.CellNeighbors[i])
				if (world.FinalLand[j])
					gradient += (dirs[j] - dirs[i]).Normalized() * ((int)cells[j].Elevation - (int)cells[i].Elevation);
			if (wind[i].Length() < 0.1f || gradient.Length() < 0.5f) continue;
			float alignment = wind[i].Normalized().Dot(gradient.Normalized());
			if (Math.Abs(alignment) < 0.5f) continue;
			clear++;
			if (delta * alignment < 0) opposite++;
		}
		return $"{changed},{clear},{opposite}";
	}

	static string RiverCounts(WorldFacts world, WorldFacts withoutShadow)
	{
		int changed = 0, closed = 0, large = 0;
		for (int i = 0; i < world.Rivers.IsRiver.Length; i++)
			if (world.Rivers.IsRiver[i] != withoutShadow.Rivers.IsRiver[i]) changed++;
		foreach (int outlet in world.RiverTopology.Outlets)
		{
			if (world.Basins.TerminatesAtOcean[outlet]) continue;
			closed++;
			if (world.Rivers.DischargeM3s(outlet) >= 500) large++;
		}
		return $"{world.RiverTopology.RiverCellCount},{changed},{closed},{large}";
	}

	// 同一流域分两种顺序累计。核对复用出口汇水面积会否改变存档中的 double。
	static string BasinAreas(WorldFacts world)
	{
		var basins = world.Basins;
		int differences = 0;
		double largest = 0;
		for (int basin = 0; basin < basins.BasinCount; basin++)
		{
			int outlet = basins.Outlet[basin];
			Program.True(basins.Area[basin] == world.Rivers.FlowAccum[outlet], $"流域 {basin} 出口集水格数不符");
			double delta = Math.Abs(basins.AreaKm2[basin] - world.Rivers.FlowAccumKm2[outlet]);
			if (delta > 0) differences++;
			largest = Math.Max(largest, delta);
		}
		return FormattableString.Invariant($"{basins.BasinCount},{differences},{largest:G5}");
	}
}
