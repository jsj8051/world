namespace World.Logic;

public enum SurfaceKind : byte { Ocean, Land, Lake }

/// <summary>陆地和海洋相对海平面计高，湖底相对所在湖面计高。河格属于陆地。</summary>
public readonly record struct CellSurface(SurfaceKind Kind, float RelativeHeightM)
{
	public bool IsWater => Kind != SurfaceKind.Land;
}

/// <summary>仅查询最终地形与湖泊，不另存逐格掩码。洼地编号可以独立于排水流域。</summary>
public sealed class SurfaceMap
{
	internal TerrainFacts Terrain { get; }
	internal LakeState Lakes { get; }
	internal float SeaLevelM { get; }
	internal int Count => Terrain.HeightM.Length;

	internal SurfaceMap(TerrainFacts terrain, LakeState lakes, float seaLevelM)
	{
		if (seaLevelM != terrain.SeaLevelM)
			throw new System.ArgumentException("地表与地形海平面不一致", nameof(seaLevelM));
		(Terrain, Lakes, SeaLevelM) = (terrain, lakes, seaLevelM);
	}

	internal bool HasSameSource(SurfaceMap other) => Terrain == other.Terrain && Lakes == other.Lakes;

	public CellSurface this[int cell]
	{
		get
		{
			float height = Terrain.HeightM[cell];
			if (!Terrain.FinalLand[cell]) return new(SurfaceKind.Ocean, height - SeaLevelM);
			if (Lakes.LakeCount > 0)
			{
				int basin = Lakes.DepressionIdOf[cell];
				int lake = basin < 0 ? -1 : Lakes.LakeOfBasin[basin];
				if (lake >= 0 && height < Lakes.SurfaceElevationM[lake])
					return new(SurfaceKind.Lake, height - Lakes.SurfaceElevationM[lake]);
			}
			return new(SurfaceKind.Land, height - SeaLevelM);
		}
	}
}
