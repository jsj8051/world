using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>按生成时选定的布局合成陆面和洋底。</summary>
internal static class BaseSurface
{
	/// <summary>陆面和洋底合成后保留原始陆壳及内陆程度，用于静态地形的高原选址。</summary>
	internal static (float[] HeightM, bool[] Continental, float[] Inland) Build(
		Ball ball, int seed, TerrainSpec terrain, OceanFloorSpec oceanFloor, CrustField crust,
		ContinentLayout layout)
	{
		float scale = ElevationScale.From(terrain);
		float seaM = terrain.SeaLevelM / scale;
		var continental = ContinentalMask(crust);
		var margin = ContinentalMargin.Build(ball, seed, terrain, continental);
		float landBaseDropM = layout == ContinentLayout.Archipelago ? terrain.ArchipelagoBaseDropM : 0f;
		var land = LandFieldOps.Build(ball, seed, terrain, continental,
			terrain.LandBaseM - landBaseDropM, margin, seaM, layout);
		if (layout == ContinentLayout.Earthlike)
			ContinentalReliefAmplitude.Limit(ball, terrain, continental, land);
		var height = land.HeightM;
		float abyssDepth = (float)(oceanFloor.AbyssElevationM() / scale);
		var ocean = OceanDepthOps.Build(ball, seed, terrain, continental, abyssDepth, margin);
		for (int i = 0; i < height.Length; i++)
		{
			if (!continental[i]) height[i] = ocean[i];
			else if (margin != null) height[i] = margin.JoinLand(i, height[i]);
			height[i] *= scale;
		}
		InitialInlandSeaOps.Fill(ball, height, crust.Type, terrain.SeaLevelM);
		return (height, continental, land.Inland);
	}

	static bool[] ContinentalMask(CrustField crust)
	{
		var continental = new bool[crust.Type.Length];
		for (int i = 0; i < continental.Length; i++)
			continental[i] = crust.Type[i] == CrustType.Continental;
		return continental;
	}
}
