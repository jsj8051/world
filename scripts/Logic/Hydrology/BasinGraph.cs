using System;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

// 流域图：只回答"水最终汇到哪里"，不判断"这里有没有湖"，也不建 Lake / WaterLevel / 蓄水几何。
// 原子事实 = TerminalCell（水路终止陆格）+ TerminatesAtOcean（是否入海）；Kind（Ocean / Endorheic）
// 由原子事实派生，分类规则可调而事实独立可读。
// Basin 成员 = 陆格（FinalLand），海格是出口不是成员（BasinId = −1）；同一终止陆格 ⇒ 同一 BasinId。
// 只读不改：不回写 RiverNetwork / RiverGraph 的任何数组。
// 不依赖 Placement / Feature 生成器 / FinalSpatialIndex / 气候生成器。
public sealed class BasinGraph
{
	internal BasinGraph() { }

	/// <summary>流域分类（派生自原子事实 TerminatesAtOcean）。</summary>
	public enum BasinKind { Ocean, Endorheic }

	/// <summary>每格所属流域（海格 = −1）。</summary>
	public ReadOnlyColumn<int> BasinId { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>原子事实：每格水路的终止陆格（最后一个陆格，其下游是海或自身无下游）。</summary>
	public ReadOnlyColumn<int> TerminalCell { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>原子事实：该格的水是否最终入海（终止陆格的下游是海格）。</summary>
	public ReadOnlyColumn<bool> TerminatesAtOcean { get; internal init; } = ReadOnlyColumn<bool>.Empty;

	public int BasinCount => Outlet.Length;
	/// <summary>每流域的分类（派生；Ocean = 0 / Endorheic = 1）。</summary>
	public ReadOnlyColumn<int> Kind { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>每流域的出口（= 终止陆格；Ocean 流域可由此追溯到海）。</summary>
	public ReadOnlyColumn<int> Outlet { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>每流域的成员格数（拓扑量；陆格；Σ = 全部陆格数 ⇒ 不重复计数、不漏格）。</summary>
	public ReadOnlyColumn<int> Area { get; internal init; } = ReadOnlyColumn<int>.Empty;
	/// <summary>流域内各格的真实球面面积之和（km²）。</summary>
	public ReadOnlyColumn<double> AreaKm2 { get; internal init; } = ReadOnlyColumn<double>.Empty;

	public int OceanBasinCount { get; internal init; }
	public int EndorheicBasinCount => BasinCount - OceanBasinCount;

	/// <summary>按下游链构造流域，并累计实际面积。</summary>
	internal static BasinGraph Build(Ball ball, ReadOnlySpan<bool> land, ReadOnlySpan<int> downstream)
	{
		ArgumentNullException.ThrowIfNull(ball);
		if (land.Length != ball.CellDirs.Length) throw new ArgumentException("陆海掩码必须与网格等长", nameof(land));
		var partition = BasinPartition.Build(land, downstream);
		var terminals = new int[land.Length];
		var drainsToOcean = new bool[land.Length];
		var area = new int[partition.BasinCount];
		var areaKm2 = new double[partition.BasinCount];
		var cellAreas = ball.ExactCellAreasKm2;
		for (int cell = 0; cell < land.Length; cell++)
		{
			int basin = partition.BasinId[cell];
			terminals[cell] = basin < 0 ? -1 : partition.Outlet[basin];
			if (basin < 0) continue;
			drainsToOcean[cell] = partition.Kind[basin] == (int)BasinKind.Ocean;
			area[basin]++;
			areaKm2[basin] += cellAreas[cell];
		}

		int oceanCount = 0;
		foreach (int kind in partition.Kind)
			if (kind == (int)BasinKind.Ocean) oceanCount++;

		return new BasinGraph
		{
			BasinId = ReadOnlyColumn.Own(partition.BasinId),
			Outlet = ReadOnlyColumn.Own(partition.Outlet),
			Kind = ReadOnlyColumn.Own(partition.Kind),
			TerminalCell = ReadOnlyColumn.Own(terminals),
			TerminatesAtOcean = ReadOnlyColumn.Own(drainsToOcean),
			Area = ReadOnlyColumn.Own(area),
			AreaKm2 = ReadOnlyColumn.Own(areaKm2),
			OceanBasinCount = oceanCount,
		};
	}
}
