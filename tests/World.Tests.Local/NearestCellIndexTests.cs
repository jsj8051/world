using System.Linq;
using System.Threading.Tasks;
using World.H3Grid;

namespace World.Tests;

internal static class NearestCellIndexTests
{
	internal static void ImportedOrder()
	{
		var original = new Ball(2, 2f);
		var imported = new Ball(2, 2f, original.CellIds.Reverse().ToArray());
		Parallel.For(0, 4, _ =>
		{
			var index = imported.NearestCells;
			for (int i = 0; i < imported.CellDirs.Length; i++)
				Program.True(index.Nearest(imported.CellDirs[i]) == i, "反序球壳最近格下标错位");
			Program.True(ReferenceEquals(index, imported.NearestCells) && !ReferenceEquals(index, original.NearestCells),
				"最近格索引应随所属球壳复用");
		});
	}
}
