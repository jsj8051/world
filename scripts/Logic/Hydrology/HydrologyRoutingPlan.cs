using System;
using System.Linq;
using World.H3Grid;

namespace World.Logic;

/// <summary>固定地形的流向与上游遍历顺序。演化沿用默认填洼策略，静态河谷沿真实地表排水。</summary>
internal sealed class HydrologyRoutingPlan
{
	readonly Ball _ball;
	readonly float[] _sourceHeightM;
	readonly float _seaLevelM;
	internal HydrologyRoutingSurface Surface { get; }
	internal HydrologyFlowTopology Flow { get; }
	internal int[] UpstreamFirst { get; }

	internal HydrologyRoutingPlan(Ball ball, float[] sourceHeightM, float seaLevelM, bool? useFill = null)
	{
		_ball = ball;
		_sourceHeightM = sourceHeightM;
		_seaLevelM = seaLevelM;
		Surface = new HydrologyRoutingSurface();
		Surface.Generate(ball, sourceHeightM, seaLevelM, useFill);
		Flow = new HydrologyFlowTopology(ball, Surface.RoutingHeightM, seaLevelM);
		UpstreamFirst = Enumerable.Range(0, sourceHeightM.Length)
			.OrderByDescending(cell => Surface.RoutingHeightM[cell]).ToArray();
	}

	internal void ValidateSource(Ball ball, float[] sourceHeightM, float seaLevelM)
	{
		if (!ReferenceEquals(_ball, ball) || !ReferenceEquals(_sourceHeightM, sourceHeightM) || _seaLevelM != seaLevelM)
			throw new ArgumentException("水文路由计划必须来自本轮同一网格、地形与海平面");
	}
}
