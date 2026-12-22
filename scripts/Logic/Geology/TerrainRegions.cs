using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

internal readonly record struct TerrainRegion(Landform Form, ElevationLevel Elevation);

/// <summary>由海陆基底、山带、高原和沉降区布置地貌。河床下切不会把山地变成平原。</summary>
internal static class TerrainRegions
{
	internal static (TerrainRegion[] Regions, float[] Relief) Generate(Ball ball, float[] coast,
		HighlandOps.Field highlands, float sea, float scale, int seed)
	{
		var regions = new TerrainRegion[coast.Length];
		var relief = (float[])coast.Clone();
		var detail = new SphericalFbmNoise(seed ^ 0x23CE51, 460f, 2);
		var belt = (float[])highlands.MountainM.Clone();
		FieldBlurOps.Blur(ball, belt, 0.72f, 2);
		for (int i = 0; i < regions.Length; i++)
		{
			if (coast[i] <= sea) continue;
			float foundation = (coast[i] - sea) / scale;
			float ridge = belt[i], platform = highlands.PlateauM[i], basin = highlands.SubsidenceM[i];
			float texture = detail.Sample(ball.CellDirs[i]);
			float rise = foundation + 0.7f * ridge + 0.56f * platform;
			float margin = MathOps.Smoothstep(0, 12, foundation);
			float rank = Math.Max(0, rise - Math.Min(rise * 0.72f, basin) + texture * Math.Min(24, rise * 0.75f));
			var form = ridge > 85 && ridge > platform * 0.65f ? Landform.MountainRange
				: basin > 12 && basin > ridge ? Landform.Basin
				: platform > 45 && platform > ridge || rank > 91 && ridge < 30 ? Landform.Plateau
				: ridge > 38 || rank > 110 ? Landform.Mountains
				: ridge > 12 || rank > 27 && texture > -0.18f ? Landform.Hills : Landform.Plain;
			// 等级内的分数仅确定坡向和山脊细节，避免在等高平原上截断河流。
			float slope = form switch
			{
				Landform.Plain => rank * 0.75f,
				Landform.Hills => rank * 0.9f,
				Landform.MountainRange => rank * 1.15f,
				_ => rank,
			};
			float vertical = foundation + margin * (slope - foundation);
			float relative = 390 * MathF.Tanh(vertical / 390) * scale;
			relief[i] = Math.Max(MathF.BitIncrement(sea), sea + relative);
			regions[i] = new(form, Level(relief[i] - sea));
		}
		return (regions, relief);
	}

	internal static ElevationLevel Level(float aboveSea) => aboveSea switch
	{
		<= 0 => ElevationLevel.Ocean, < 200 => ElevationLevel.Lowland, < 600 => ElevationLevel.Low,
		< 1500 => ElevationLevel.Medium, < 3000 => ElevationLevel.High, _ => ElevationLevel.VeryHigh
	};
}
