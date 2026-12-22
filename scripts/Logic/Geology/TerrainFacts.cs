using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>最终地形。高程、海陆划分和两侧的岸距取自同一地表。</summary>
public sealed class TerrainFacts
{
	internal TerrainFacts(Ball grid, float seaLevelM) => (Grid, SeaLevelM) = (grid, seaLevelM);
	internal Ball Grid { get; }
	internal float SeaLevelM { get; }

	public ReadOnlyColumn<float> HeightM { get; internal init; }
	public ReadOnlyColumn<bool> FinalLand { get; internal init; }
	public ReadOnlyColumn<float> FinalLandFraction { get; internal init; }
	public ReadOnlyColumn<int> FinalLandmassId { get; internal init; }
	public int FinalLandmassCount { get; internal init; }
	public ReadOnlyColumn<int> FinalDistToCoast { get; internal init; }
	public ReadOnlyColumn<int> FinalDistToLand { get; internal init; }
	internal ReadOnlyColumn<int> NearestLandmassId { get; init; }

	/// <summary>从调用方保留的高程视图建立独立地形，不接管来源列。</summary>
	internal static TerrainFacts FromHeight(Ball ball, ReadOnlySpan<float> heightM, float seaLevelM)
		=> FromOwnedHeight(ball, heightM.ToArray(), seaLevelM);

	/// <summary>接管独占的定形结果，保留与最终路由的来源关联。</summary>
	internal static TerrainFacts FromOwnedHeight(Ball ball, float[] heightM, float seaLevelM)
	{
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(heightM);
		if (heightM.Length != ball.CellIds.Length)
			throw new ArgumentException("高度数量与格数不一致", nameof(heightM));

		var land = Array.ConvertAll(heightM, height => height > seaLevelM);
		var (labels, count) = GridConnectivity.Components(ball, i => land[i]);
		var distances = GridConnectivity.PartitionHops(ball, labels);
		return new TerrainFacts(ball, seaLevelM)
		{
			HeightM = ReadOnlyColumn.Own(heightM),
			FinalLand = ReadOnlyColumn.Own(land),
			FinalLandFraction = ReadOnlyColumn.Own(LandFractions(ball, land, distances.ToInside, distances.ToOutside)),
			FinalLandmassId = ReadOnlyColumn.Own(labels),
			FinalLandmassCount = count,
			FinalDistToCoast = ReadOnlyColumn.Own(distances.ToOutside),
			FinalDistToLand = ReadOnlyColumn.Own(distances.ToInside),
			NearestLandmassId = ReadOnlyColumn.Own(distances.NearestLabel),
		};
	}

	static float[] LandFractions(Ball ball, bool[] land, int[] toLand, int[] toSea)
	{
		var fraction = new float[land.Length];
		for (int i = 0; i < land.Length; i++)
		{
			if (toLand[i] != 1 && toSea[i] != 1)
			{
				fraction[i] = land[i] ? 1f : 0f;
				continue;
			}
			var neighbors = ball.CellNeighbors[i];
			int count = land[i] ? 1 : 0;
			foreach (int j in neighbors)
				if (land[j]) count++;
			fraction[i] = (float)count / (neighbors.Length + 1);
		}
		return fraction;
	}
}
