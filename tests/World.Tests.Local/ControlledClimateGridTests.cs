using System;
using System.Linq;

namespace World.Tests;

static class ControlledClimateGridTests
{
	internal static void FragmentationPreservesAreaLatitudeAndRelief()
	{
		foreach (int step in new[] { 2, 1 }) VerifyGrid(step);
	}

	static void VerifyGrid(int step)
	{
		var geometry = new ControlledClimateGrid(step);
		var grids = ControlledClimateGrid.Layouts.Select(layout => geometry.Build(layout)).ToArray();
		foreach (var grid in grids)
		{
			Program.Near(geometry.LandArea(grid), geometry.LandArea(grids[0]), 0,
				"受控组必须精确保持球面陆地面积，而不仅是总格数相近");
			for (int row = 0; row < geometry.Rows; row++)
			{
				int landCells = Enumerable.Range(row * geometry.Columns, geometry.Columns)
					.Count(cell => grid.Land[cell]);
				int expected = row >= geometry.FirstLandRow
					&& row < geometry.FirstLandRow + geometry.LandRows ? geometry.Columns / 3 : 0;
				Program.True(landCells == expected, "各纬带的陆地面积和纬度分布必须相同");
			}
			for (int cell = 0; cell < grid.Count; cell++)
				Program.Near(grid.HeightM[cell], grid.Land[cell] ? 100 : -1000, 0, "陆地与海底高程不能随布局改变");
		}
		var components = grids.Select(ControlledClimateGrid.LandmassCount).ToArray();
		Program.True(components.SequenceEqual(new[] { 1, 8, 750 }), "必须真实生成单大陆、数块大陆和独立小岛，不能只改样本名称");
		var meanDistance = grids.Select(grid => Enumerable.Range(0, grid.Count).Where(cell => grid.Land[cell])
			.Average(cell => grid.DistToCoast[cell])).ToArray();
		Program.True(meanDistance[0] > meanDistance[1] && meanDistance[1] > meanDistance[2], "破碎化应真实降低陆格距海深度");
		Program.True(grids[2].DistToCoast.Where((_, cell) => grids[2].Land[cell]).All(distance => distance <= 2 / step),
			"小岛组的内部距海深度必须受实际岛宽约束");
	}
}
