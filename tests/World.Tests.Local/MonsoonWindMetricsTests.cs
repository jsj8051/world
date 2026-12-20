using System.Linq;
using Godot;

namespace World.Tests;

static class MonsoonWindMetricsTests
{
	internal static void ReversalRequiresNonCalmWinterOffshoreAndSummerOnshore()
	{
		var inward = Vector3.Right;
		var reversed = MonsoonWindMetrics.Measure(-inward * 0.3f, inward * 0.4f, inward);
		Program.True(reversed.StrictReversal && reversed.DirectionReversed && reversed.CoastNormalReversed,
			"有强度的冬离岸、夏向岸反转应被识别");
		var calm = MonsoonWindMetrics.Measure(-inward * 0.001f, inward * 0.4f, inward);
		Program.True(!calm.Active && calm.TurnDegrees == null && !calm.StrictReversal, "静风不能产生有意义的反转角");
		var backward = MonsoonWindMetrics.Measure(inward * 0.3f, -inward * 0.4f, inward);
		Program.True(backward.DirectionReversed && !backward.StrictReversal, "冬向岸、夏离岸不能算作目标季风型反转");
		var alongshore = MonsoonWindMetrics.Measure(Vector3.Up * 0.3f, Vector3.Down * 0.4f, inward);
		Program.True(alongshore.DirectionReversed && !alongshore.CoastNormalReversed && !alongshore.StrictReversal,
			"只沿岸转向不能被当作冬离岸、夏向岸");
	}

	internal static void SeasonsFollowHemisphereAndAverageVectors()
	{
		var monthly = Enumerable.Range(0, 12).Select(_ => new[] { Vector3.Zero }).ToArray();
		monthly[11][0] = Vector3.Right * 0.6f;
		monthly[0][0] = Vector3.Left * 0.3f;
		monthly[1][0] = Vector3.Left * 0.3f;
		monthly[5][0] = monthly[6][0] = monthly[7][0] = Vector3.Right * 0.3f;
		Program.Near(MonsoonWindMetrics.SeasonalMean(monthly, 0, true, false).Length(), 0, 1e-6,
			"季节风应先平均矢量，不能将标量风速当作平均风");
		Program.Near(MonsoonWindMetrics.SeasonalMean(monthly, 0, true, true).X, 0.3, 1e-6, "北半球夏季取 JJA");
		Program.Near(MonsoonWindMetrics.SeasonalMean(monthly, 0, false, false).X, 0.3, 1e-6, "南半球冬季取 JJA");
		Program.Near(MonsoonWindMetrics.SeasonalMean(monthly, 0, false, true).Length(), 0, 1e-6, "南半球夏季取 DJF");
	}
}
