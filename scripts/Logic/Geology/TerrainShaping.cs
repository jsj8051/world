using System;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>候选地表只使用海岸和起伏选择。</summary>
internal readonly record struct SurfaceShaping(bool ShapeCoast, bool ShapeRegionalRelief)
{
	internal static SurfaceShaping Bind(AlgorithmChoice coast, AlgorithmChoice relief, TerrainSpec terrain, OceanFloorSpec ocean)
	{
		if (terrain == null || ocean == null) throw new ArgumentException("地形合成缺少地形或海盆参数");
		if (!float.IsFinite(terrain.SeaLevelM) || !float.IsFinite(terrain.VerticalScale))
			throw new ArgumentException("地形合成的海平面和垂直倍率必须有限");
		try { ocean.Validate(); }
		catch (ArgumentOutOfRangeException error)
		{
			throw new ArgumentException($"地形合成的海盆参数 {error.ParamName} 超出范围", error);
		}
		return new(
			TerrainShaping.Enabled(coast, "地形/海岸", "fixed", "regional"),
			TerrainShaping.Enabled(relief, "地形/区域起伏", "base", "regional"));
	}

	internal float[] Coast(Ball grid, int seed, float[] height, float sea, float scale,
		ContinentLayout layout, CrustField crust)
	{
		if (!ShapeCoast) return height;
		var coast = CoastalRelief.Shape(grid, seed, height, sea, scale, layout);
		InitialInlandSeaOps.Fill(grid, coast, crust.Type, sea);
		MarinePassages.Reopen(grid, height, coast, sea);
		return coast;
	}

	internal float[] Relief(Ball grid, float[] height, HighlandOps.Field highlands, int seed, TerrainSpec terrain)
		=> ShapeRegionalRelief ? RegionalRelief.Shape(grid, height, highlands, seed, terrain) : height;
}

/// <summary>定形的地貌规则。选路和径流由水文领域另行绑定。</summary>
internal readonly record struct RiverbedShaping(bool CarveValleys,
	bool FormAlluvialPlains, bool ExtendDeltas)
{
	internal static RiverbedShaping Bind(WorldAlgorithms choices, TerrainSpec terrain)
	{
		if (!float.IsFinite(terrain.PlainsIncisionM))
			throw new ArgumentException("地形/刻谷的下切深度必须为有限米数");
		var shaping = new RiverbedShaping(
			TerrainShaping.Enabled(choices.Carving, "地形/刻谷", "none", "valley"),
			TerrainShaping.Enabled(choices.Alluvium, "地形/冲积平原", "none", "bank"),
			TerrainShaping.Enabled(choices.Deltas, "地形/三角洲", "none", "extend"));
		if (!shaping.CarveValleys && (shaping.FormAlluvialPlains || shaping.ExtendDeltas))
			throw new ArgumentException("地形/刻谷已关闭，冲积平原与三角洲需同时选择 none");
		return shaping;
	}

	internal float[] Shape(ValleyDrainage drainage, float incisionM)
	{
		if (!CarveValleys) return drainage.ElevationM.ToArray();
		var height = ValleyCarver.Carve(drainage, incisionM, FormAlluvialPlains);
		if (ExtendDeltas && incisionM > 0)
			RiverDelta.ExtendMouths(drainage.Grid, drainage.Downstream, drainage.IsOcean, drainage.UpstreamAreaKm2,
				height, drainage.SeaLevelM);
		return height;
	}
}

internal static class TerrainShaping
{
	internal static bool Enabled(AlgorithmChoice choice, string step, string basic, string enhanced)
	{
		var id = choice.RequireVersionOne(step);
		if (id == basic) return false;
		if (id == enhanced) return true;
		throw choice.Unknown(step);
	}
}
