using System;
using World.Data;
using World.Utils;

namespace World.Logic;

/// <summary>按固定河床汇总年径流与季节分量。</summary>
public sealed record RiverNetwork
{
	internal RiverNetwork(RunoffSource source = null) => Source = source;
	internal RunoffSource Source { get; }

	/// <summary>下游格索引。入海时指向海格，海格和内流终点为 −1。</summary>
	public ReadOnlyColumn<int> Downstream { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>汇流累积（上游格数 + 1，含自身；海格恒 1）。拓扑量，res 一变含义就变。</summary>
	public ReadOnlyColumn<int> FlowAccum { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>上游各格实际面积之和（km²）。</summary>
	public ReadOnlyColumn<double> FlowAccumKm2 { get; internal init; } = ReadOnlyColumn<double>.Empty;
	/// <summary>河流掩码（FinalLand ∧ 汇流达到阈值）。</summary>
	public ReadOnlyColumn<bool> IsRiver { get; internal init; } = ReadOnlyColumn<bool>.Empty;
	/// <summary>无下游的内流终点格数。</summary>
	public int SinkCount { get; internal init; }
	/// <summary>径流累积体积（km³/年），逐格按实际面积折算后汇总。</summary>
	public ReadOnlyColumn<double> RunoffAccumKm3 { get; internal init; } = ReadOnlyColumn<double>.Empty;
	/// <summary>河床调整流向前的自然低点数。</summary>
	public int DepressionCount { get; internal init; }

	/// <summary>以北半球盛夏为正的季节分量。各支流按真实来水量叠加。</summary>
	public ReadOnlyColumn<double> SeasonalRunoffKm3 { get; internal init; }
	const double FlowPerKm3 = 1e9 / (365 * 86400d);

	public double DischargeM3s(int cell, int month = 0)
	{
		SeasonalCycle.Validate(month);
		if (Downstream[cell] < 0) return 0;
		double volume = RunoffAccumKm3[cell];
		if (month > 0) volume += SeasonalRunoffKm3[cell] * SeasonalCycle.SummerPhase(month, northern: true);
		return volume * FlowPerKm3;
	}

	// 以最枯月是否仍能持续供水区分常年河与季节河。
	public bool IsSeasonal(int cell) => IsRiver[cell]
		&& (RunoffAccumKm3[cell] - Math.Abs(SeasonalRunoffKm3[cell])) * FlowPerKm3 < MappedMeanDischargeM3s;

	internal const double MappedMeanDischargeM3s = 10;
	internal static RiverNetwork FromRunoff(HydrologyRoutingPlan plan, ClimateFacts climate, AlgorithmChoice rule,
		int[] counts, double[] areas, double[] volumes, double[] seasonal)
	{
		return new RiverNetwork(RunoffSource.Generated(climate, plan.Origin, rule))
		{
			DepressionCount = plan.Flow.DepressionCount,
			Downstream = plan.Flow.Downstream,
			SinkCount = plan.Flow.SinkCount,
			FlowAccum = ReadOnlyColumn.Own(counts),
			FlowAccumKm2 = ReadOnlyColumn.Own(areas),
			RunoffAccumKm3 = ReadOnlyColumn.Own(volumes),
			SeasonalRunoffKm3 = ReadOnlyColumn.Own(seasonal),
		};
	}
}
