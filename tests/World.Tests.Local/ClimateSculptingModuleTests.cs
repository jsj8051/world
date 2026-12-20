using System;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;

namespace World.Tests;

/// <summary>钉住气候雕刻模块的无时间状态与单轮同源口径。</summary>
static class ClimateSculptingModuleTests
{
	internal static void SingleCoastalWarmthSourceIsAdopted()
	{
		var world = BuildTerrain();
		var climate = new ClimatePipeline();
		climate.Run(world.Ball, world.Terrain, world.SeaLevelM, world.Spec.Climate, world.Spec.Seed,
			CancellationToken.None, CoarseFor(world.Ball));

		Program.True(climate.CoastalWarmth.Length == world.Ball.CellIds.Length
			&& climate.OceanCurrents.Warmth.SequenceEqual(climate.CoastalWarmth),
			"存档洋流冷暖必须与温度、降水和生物群系消费的冷暖逐位同源");
	}

	internal static void RepeatedRunsHaveNoCrossRoundState()
	{
		var world = BuildTerrain();
		var coarse = CoarseFor(world.Ball);
		var first = new ClimatePipeline();
		first.Run(world.Ball, world.Terrain, world.SeaLevelM, world.Spec.Climate, world.Spec.Seed,
			CancellationToken.None, coarse);
		var second = new ClimatePipeline();
		second.Run(world.Ball, world.Terrain, world.SeaLevelM, world.Spec.Climate, world.Spec.Seed,
			CancellationToken.None, coarse);

		Program.True(first.Temperature.AnnualC.SequenceEqual(second.Temperature.AnnualC)
			&& first.Precipitation.AnnualMm.SequenceEqual(second.Precipitation.AnnualMm)
			&& first.OceanCurrents.Warmth.SequenceEqual(second.OceanCurrents.Warmth),
			"相同地形与配置必须逐位复现，气候不得保留跨轮状态");
	}

	internal static void DerivedModulesShareOneRound()
	{
		var spec = new WorldSpec { Seed = 42 };
		var simulation = new WorldGenSimulation(1, 2f);
		LegacyWorldGeneration.RunStatic(simulation, spec);
		var sculpting = new WorldSculptingGeneration(simulation.Facts, spec);
		var candidate = sculpting.PrepareNext(CancellationToken.None);
		var data = candidate.Round.Data;

		Program.True(
			data.Read<ClimateSculptingModule.Result>(ClimateSculptingModule.ModuleId).Round.Index == 1
			&& data.Read<HydrologySculptingModule.Result>(HydrologySculptingModule.ModuleId).Round.Index == 1
			&& data.Read<BiomeSculptingModule.Result>(BiomeSculptingModule.ModuleId).Round.Index == 1,
			"气候、水文、群系模块输出必须属于同一个雕刻轮");
	}

	internal static void CachedWindGeometryKeepsTerrainAndRotationCurrent()
	{
		var ball = new Ball(1, 2);
		var heights = new float[ball.CellIds.Length];
		var grid = ClimateGrid.FromArrays(ball.CellDirs, ball.CellNeighbors, new bool[heights.Length], heights,
			neighborKm: SpatialScale.Of(ball).NeighborCenterKm);
		var spec = new ClimateSpec();
		var fixedGeometry = DiagnosticWindModel.BuildStaticGeometry(grid.Dirs, grid.Neighbors, grid.NeighborKm);
		var original = DiagnosticWindModel.BuildGeometry(grid, spec, fixedGeometry);
		int cell = Array.FindIndex(ball.CellDirs, p => p.Y > .5f && p.Y < .8f);
		heights[cell] = 4000;
		spec.RotationSpeed *= 2; spec.Prograde = !spec.Prograde;
		var updated = DiagnosticWindModel.BuildGeometry(grid, spec, fixedGeometry);
		var rebuilt = DiagnosticWindModel.BuildGeometry(grid, spec);
		Program.True(updated.TerrainMobility.SequenceEqual(rebuilt.TerrainMobility)
			&& updated.Coriolis.SequenceEqual(rebuilt.Coriolis), "Cached geometry must preserve a fresh terrain and rotation response");
		Program.True(updated.TerrainMobility[cell] < original.TerrainMobility[cell]
			&& updated.Coriolis[cell] * original.Coriolis[cell] < 0,
			"Changing elevation and rotation direction cannot be hidden by the geometry cache");
		Program.True(ReferenceEquals(original.GradientWeights, updated.GradientWeights),
			"Unchanged grid gradients reuse the same immutable stencil");
		var differentScale = ClimateGrid.FromArrays(ball.CellDirs, ball.CellNeighbors, grid.Land, heights,
			neighborKm: grid.NeighborKm * 2);
		Program.Throws(() => DiagnosticWindModel.BuildGeometry(differentScale, spec, fixedGeometry),
			"A cache cannot be used with a different physical grid spacing");
	}

	static (Ball Ball, TerrainPipeline Terrain, WorldSpec Spec, float SeaLevelM) BuildTerrain()
	{
		var spec = new WorldSpec { Seed = 42 };
		var simulation = new WorldGenSimulation(1, 2f);
		LegacyWorldGeneration.RunStatic(simulation, spec);
		return (simulation.Ball, simulation.Terrain, spec, simulation.Facts.SeaLevelM);
	}

	static CoarseLayer CoarseFor(Ball ball) => ball.Res > 2 ? CoarseLayer.Parent(ball, 2) : null;
}
