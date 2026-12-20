using System;

namespace World.Data.Civilization;

/// <summary>
/// 轻量文明演化的参数：初始村庄数、初始间距、人口增长与分裂门槛。
/// 只描述演化怎么走，不持有世界事实或随机数状态。
/// </summary>
public sealed record CivilizationRules
{
	public static CivilizationRules Default { get; } = new();

	/// <summary>初始村庄目标数（受最小间距限制，可能达不到）。</summary>
	public int InitialSettlements { get; init; } = 240;

	/// <summary>初始村庄之间的最小球面间距（弧度）。</summary>
	public double InitialSpacingRad { get; init; } = 0.10;

	/// <summary>初始村庄人口（人）。</summary>
	public float InitialPopulation { get; init; } = 40f;

	/// <summary>每回合人口增长率（logistic 内禀增长率）。</summary>
	public float GrowthRate { get; init; } = 0.035f;

	/// <summary>人口达到承载人口的比例时触发分裂。</summary>
	public float SplitPopulationFraction { get; init; } = 0.75f;

	/// <summary>分裂时迁往新村庄的人口占母村人口的比例。</summary>
	public float SplitPopulationShare { get; init; } = 0.25f;

	/// <summary>村庄总数上限（含初始村庄）。</summary>
	public int MaxSettlements { get; init; } = 4000;

	/// <summary>分裂选址在几跳邻域内寻找空格。</summary>
	public int SplitSearchHops { get; init; } = 2;

	public void Validate()
	{
		if (InitialSettlements <= 0)
			throw new ArgumentOutOfRangeException(nameof(InitialSettlements), InitialSettlements, "初始村庄数必须为正。");
		if (!double.IsFinite(InitialSpacingRad) || InitialSpacingRad <= 0 || InitialSpacingRad > Math.PI)
			throw new ArgumentOutOfRangeException(nameof(InitialSpacingRad), InitialSpacingRad, "初始间距必须在 (0, π] 弧度内。");
		if (!(InitialPopulation > 0f))
			throw new ArgumentOutOfRangeException(nameof(InitialPopulation), InitialPopulation, "初始人口必须为正。");
		if (!(GrowthRate > 0f))
			throw new ArgumentOutOfRangeException(nameof(GrowthRate), GrowthRate, "增长率必须为正。");
		if (!(SplitPopulationFraction > 0f && SplitPopulationFraction < 1f))
			throw new ArgumentOutOfRangeException(nameof(SplitPopulationFraction), SplitPopulationFraction, "分裂门槛必须在 (0, 1) 内。");
		if (!(SplitPopulationShare > 0f && SplitPopulationShare < 1f))
			throw new ArgumentOutOfRangeException(nameof(SplitPopulationShare), SplitPopulationShare, "分裂迁出比例必须在 (0, 1) 内。");
		if (MaxSettlements < InitialSettlements)
			throw new ArgumentOutOfRangeException(nameof(MaxSettlements), MaxSettlements, "村庄上限不能小于初始村庄数。");
		if (SplitSearchHops is < 1 or > 3)
			throw new ArgumentOutOfRangeException(nameof(SplitSearchHops), SplitSearchHops, "分裂选址跳数必须在 1–3 内。");
	}
}
