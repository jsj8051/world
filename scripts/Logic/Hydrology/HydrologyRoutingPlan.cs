using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>一次选路的身份。保留规则和定形阶段，不反向引用高程副本、流向和排序工作区。</summary>
internal sealed class RoutingOrigin(AlgorithmChoice method, bool afterCarving)
{
	internal AlgorithmChoice Method { get; } = method;
	internal bool AfterCarving { get; } = afterCarving;
}

/// <summary>固定地形的流向与上游遍历顺序。静态河谷沿实际河床排水。</summary>
internal sealed class HydrologyRoutingPlan
{
	readonly Ball _ball;
	readonly float[] _sourceHeightM;
	readonly float _seaLevelM;
	internal Ball Grid => _ball;
	internal float SeaLevelM => _seaLevelM;
	internal RoutingOrigin Origin { get; }
	internal HydrologyFlowTopology Flow { get; }
	internal ReadOnlySpan<int> LandUpstreamFirst => Flow.LandUpstreamFirst.AsSpan();
	readonly double[] _upstreamArea;

	internal static HydrologyRoutingPlan ForRiverValleys(Ball ball, float[] heights, float seaLevelM)
		=> new(ball, heights, seaLevelM, HydrologyAlgorithms.ValleyConfluence, null);

	internal HydrologyRoutingPlan(Ball ball, float[] sourceHeightM, float seaLevelM)
		: this(ball, sourceHeightM, seaLevelM, HydrologyAlgorithms.LowestNeighbor, null) { }

	HydrologyRoutingPlan(Ball ball, float[] sourceHeightM, float seaLevelM,
		AlgorithmChoice method, HydrologyFlowTopology valleys)
	{
		Origin = new RoutingOrigin(method, valleys != null);
		_ball = ball;
		_seaLevelM = seaLevelM;
		// 地形列仍由调用方持有。独占选路时的高程，既不暴露写入口，也能识别原数组被原地改写。
		ArgumentNullException.ThrowIfNull(sourceHeightM);
		_sourceHeightM = sourceHeightM;
		Flow = new HydrologyFlowTopology(ball, sourceHeightM, seaLevelM, valleys,
			valleys == null && method == HydrologyAlgorithms.ValleyConfluence);
		if (valleys == null) _upstreamArea = Flow.UpstreamArea(ball);
	}

	// 汇流点调整完成后再统计汇水面积。同一份排水关系可供多次刻谷与沉积使用。
	internal ValleyDrainage ForCarving()
	{
		if (Origin.AfterCarving) throw new InvalidOperationException("最终排水关系不能替代刻谷前选路");
		ValidateSource(_ball, _sourceHeightM, _seaLevelM);
		return new ValleyDrainage(_ball, _seaLevelM, Flow.ElevationM, Flow.Downstream.AsSpan(), Flow.IsOcean.AsSpan(),
			LandUpstreamFirst, _upstreamArea);
	}

	// 刻谷始终保持已选河床严格下降。三角洲新增陆地和原入海边单独按新岸线寻路。
	internal HydrologyRoutingPlan OnCarvedSurface(float[] heights)
	{
		if (Origin.AfterCarving) throw new InvalidOperationException("只能从初始选路校正河口");
		ValidateSource(_ball, _sourceHeightM, _seaLevelM);
		return new(_ball, heights, _seaLevelM, Origin.Method, Flow);
	}

	internal void ValidateSource(Ball ball, ReadOnlyColumn<float> heights, float seaLevelM)
	{
		if (!heights.Owns(_sourceHeightM)) throw new ArgumentException("高程与路由来源不一致", nameof(heights));
		ValidateSource(ball, _sourceHeightM, seaLevelM);
	}

	internal void ValidateSource(Ball ball, float[] sourceHeightM, float seaLevelM)
	{
		if (!ReferenceEquals(_ball, ball) || !ReferenceEquals(_sourceHeightM, sourceHeightM) || _seaLevelM != seaLevelM)
			throw new ArgumentException("水文路由计划必须来自本轮同一网格、地形与海平面");
		if (!Flow.ElevationM.SequenceEqual(sourceHeightM))
			throw new ArgumentException("选路后的高程已被修改，需要重新建立水文路由", nameof(sourceHeightM));
	}
}
