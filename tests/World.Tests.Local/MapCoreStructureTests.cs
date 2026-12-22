using System;
using System.Linq;
using System.Threading;
using World.Data.Maps;
using World.Application.Loading;

namespace World.Tests;

internal static class MapCoreStructureTests
{
	public static void BuffersOwnTheirValuesAndKeepFloatBits()
	{
		float negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
		float nan = BitConverter.Int32BitsToSingle(unchecked((int)0x7fc01234));
		float[] source = { negativeZero, nan, 2f };
		var frozen = new SnapshotArray<float>(source);
		source[0] = 3;
		float[] copy = frozen.ToArray();
		copy[2] = 99;
		Program.True(BitConverter.SingleToInt32Bits(frozen[0]) == unchecked((int)0x80000000), "Signed zero was changed.");
		Program.True(BitConverter.SingleToInt32Bits(frozen[1]) == unchecked((int)0x7fc01234), "NaN payload was changed.");
		Program.True(frozen[2] == 2, "A returned copy leaked mutable storage.");
	}

	public static void StructuralErrorsKeepTheirLocationAndIndex()
	{
		try { MapStructure.Index(5, 2, "lakes.basinIdOf", index: 3); }
		catch (MapStructureException e)
		{
			Program.True(e.Issue.Code == MapIssueCode.InvalidReference && e.Issue.Location == "lakes.basinIdOf"
				&& e.Issue.ElementIndex == 3, "Structured error context was lost.");
			return;
		}
		throw new Exception("The invalid reference was accepted.");
	}

	public static void GridRejectsDuplicateIdentitiesWithoutEnumeration()
	{
		Program.Throws(() => new GridSnapshot(new ulong[] { 1, 1 }), "Repeated cell IDs were accepted.");
		Program.Throws(() => new GridSnapshot(new ulong[] { 0 }), "Zero cell ID was accepted.");
		Program.True(GridSnapshot.CellCountAtResolution(0) == 122
			&& GridSnapshot.CellCountAtResolution(4) == 288122, "Supported H3 cardinalities changed.");
		Program.Throws(() => GridSnapshot.CellCountAtResolution(5), "An unsupported resolution was accepted.");
	}

	public static void TerrainValidatesMasksAndSeaLevel()
	{
		MixedTerrain().Validate(3, 0);
		Program.Throws(() => MixedTerrain().Validate(3, 3), "A stale land mask was accepted.");
		Program.Throws(() => MixedTerrain().Validate(2, 0), "Wrong terrain length was accepted.");
		Program.Throws(() => new TerrainSnapshot(new[] { float.NaN }, new[] { false }, new[] { 0f },
			new[] { -1 }, 0, new[] { 0 }, new[] { -1 }).Validate(1, 0), "Nonfinite height was accepted.");
	}

	public static void TerrainKeepsAbsentDistanceSources()
	{
		var sea = new TerrainSnapshot(new[] { -1f, -2f }, new[] { false, false }, new[] { 0f, 0f },
			new[] { -1, -1 }, 0, new[] { 0, 0 }, new[] { -1, -1 });
		sea.Validate(2, 0);
		Program.True(sea.FinalDistToLand[0] == -1, "Absent land was normalized to zero distance.");
		Program.Throws(() => new TerrainSnapshot(new[] { -1f }, new[] { false }, new[] { 0f },
			new[] { -1 }, 0, new[] { 0 }, new[] { 0 }).Validate(1, 0), "Missing-source marker mismatch was accepted.");
	}

	public static void QueryLabelsAndDistancesMustAgree()
	{
		var terrain = MixedTerrain();
		terrain.Validate(3, 0);
		var valid = new QueryIndexSnapshot(new[] { 0, 0, 0 }, new[] { 0, 0, 1 },
			new[] { 1, 1, 1 }, new[] { 1, 0, 1 });
		valid.Validate(terrain, new[] { false, true, false });
		try
		{
			new QueryIndexSnapshot(new[] { 0, 0, 0 }, new[] { 0, 0, 2 },
				new[] { 1, 1, 1 }, new[] { 1, 0, 1 }).Validate(terrain, new[] { false, true, false });
			throw new Exception("未拒绝两列合法但不同的到陆距离");
		}
		catch (MapStructureException error) when (error.Issue.ElementIndex == 2
			&& error.Issue.Location == "queryIndex.nearestLandmassDistHops") { }
		Program.Throws(() => new QueryIndexSnapshot(new[] { 0, 0, 0 }, new[] { 0, 0, 1 },
			new[] { 0, 0, 0 }, new[] { 1, 0, 1 }).Validate(terrain, new[] { false, true, false }),
			"A nonriver nearest-object label was accepted.");
		new QueryIndexSnapshot(new[] { 0, 0, 0 }, new[] { 0, 0, 1 },
			new[] { -1, -1, -1 }, new[] { -1, -1, -1 }).Validate(terrain, new[] { false, false, false });
	}

	public static void GraphStructureRejectsCyclesAndInvalidLinks()
	{
		MapStructure.Acyclic(new[] { 1, 2, -1 }, "test.flow");
		MapStructure.Acyclic(new[] { -1, 2, -1 }, "test.flow");
		Program.Throws(() => MapStructure.Acyclic(new[] { 1, 0 }, "test.flow"), "Cycle was accepted.");
		Program.Throws(() => MapStructure.Acyclic(new[] { 0 }, "test.flow"), "Self cycle was accepted.");
		Program.Throws(() => MapStructure.Acyclic(new[] { 5 }, "test.flow"), "Out-of-range edge was accepted.");
	}

	public static void NativeGridKeepsFileOrderAndRejectsInvalidCells()
	{
		ulong[] identities = World.Utils.H3.H3.GetRes0Cells();
		Array.Reverse(identities);
		var grid = new GridSnapshot(identities);
		grid.Validate(0, 122);
		Program.True(grid.CellIds[0] == identities[0] && grid.CellIds[121] == identities[121],
			"Validation reordered the saved grid.");
		identities[0] = 1;
		Program.Throws(() => new GridSnapshot(identities).Validate(0, 122), "Invalid native H3 identity accepted.");
	}

	public static void ReorderedGridKeepsVertexAndNeighborOrder()
	{
		ulong[] cells = World.Utils.H3.H3.GetRes0Cells();
		Array.Reverse(cells);
		var ball = new World.H3Grid.Ball(0, 2f, cells);
		Program.True(ball.CellIds.SequenceEqual(cells), "导入时格子顺序发生变化");
		Program.True(ball.Vertices.Ids.SequenceEqual(cells.SelectMany(World.Utils.H3.H3.CellToVertexes)
			.Distinct().Order()), "顶点必须按原生编号去重、排序");
		int pentagons = 0;
		for (int cell = 0; cell < cells.Length; cell++)
		{
			ulong id = cells[cell];
			var expected = World.Utils.H3.H3.GridDisk(id, 1).Where(neighbor => neighbor != id).Order();
			var actual = ball.CellNeighbors[cell];
			if (actual.Length == 5) pentagons++;
			Program.True(actual.Select(index => cells[index]).SequenceEqual(expected),
				"邻格必须按原生编号排列并映射回文件格序");
		}
		Program.True(pentagons == 12, "球壳应有十二个五边形");
		cells[0] = cells[1];
		Program.True(ball.CellIds[0] != cells[0], "构造网格后外部数组不能改写格序");
		Program.Throws(() => new World.H3Grid.Ball(0, 2f, cells), "重复格号未被拒绝");
	}

	static TerrainSnapshot MixedTerrain() => new(new[] { 1f, 2f, -1f }, new[] { true, true, false },
		new[] { 0.5f, 0.5f, 0.5f }, new[] { 0, 0, -1 }, 1, new[] { 1, 1, 0 }, new[] { 0, 0, 1 });
}
