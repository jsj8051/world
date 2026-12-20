using System;
using System.Linq;
using System.Threading.Tasks;
using World.H3Grid;

namespace World.Tests;

internal static class GridAreaTests
{
	internal static void ImportedOrder()
	{
		var original = new Ball(1, 2);
		var ids = original.CellIds.Reverse().ToArray();
		var imported = new Ball(1, 2, ids);
		var expected = Array.ConvertAll(ids, SpatialScale.ExactCellAreaKm2);
		Parallel.For(0, 4, _ => Program.True(imported.ExactCellAreasKm2.SequenceEqual(expected),
			"并发首次读取与逐格 H3 结果相符"));
		Program.True(original.ExactCellAreasKm2.SequenceEqual(expected.Reverse().ToArray()),
			"同分辨率不同次序不能混用格面积");
	}
}
