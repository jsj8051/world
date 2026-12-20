using System;
using System.Collections.Generic;
using System.Linq;
using World.H3Grid;    // Ball（H3 球壳数据层）
using World.Utils;

namespace World.Logic;

/// <summary>按原始洼地地形与留存水量投影湖面、面积和体积。生产水量由逐月水循环结算，
/// 旧静态生成入口按一次年降水估算蓄水。</summary>
public sealed class LakeState
{
	/// <summary>湖数（= 形成稳定水体的内流洼地数）。</summary>
	public int LakeCount { get; private set; }
	/// <summary>
	/// 逐格所属的内流洼地单元（−1 = 不属于任何内流洼地；= 原始洼地分区的副本）。
	/// WaterTopology 靠它把河流 / 水系节点接到湖上：必须走原始地形分区，不能用填洼后的
	/// <see cref="BasinGraph.BasinId"/>——那是路由分区，填洼开启后内流流域归零 ⇒ 会接不到湖。
	/// </summary>
	public int[] DepressionIdOf { get; private set; } = Array.Empty<int>();
	/// <summary>每湖绑定的内流洼地单元号（Lake 必须绑定洼地，不允许脱离洼地的水体）。</summary>
	public int[] BasinIdOf { get; private set; } = Array.Empty<int>();
	/// <summary>流域 → 湖下标（−1 = 该流域无湖：外流流域或水量不足以成湖）。</summary>
	public int[] LakeOfBasin { get; private set; } = Array.Empty<int>();
	/// <summary>水面高程（m）。</summary>
	public float[] SurfaceElevationM { get; private set; } = Array.Empty<float>();
	/// <summary>湖面面积（km²；按所用格面积口径汇总淹没格）。</summary>
	public double[] AreaKm2 { get; private set; } = Array.Empty<double>();
	/// <summary>蓄水量（km³；= Σ(水面 − 格底) × 格面积 / 1000——几何算出，不是取 AccumMm）。</summary>
	public double[] VolumeKm3 { get; private set; } = Array.Empty<double>();
	/// <summary>最低有效溢出高程（m；= 流域外相邻格的最低高程；无外邻 = +∞）。</summary>
	public float[] SpillElevationM { get; private set; } = Array.Empty<float>();
	/// <summary>溢出点格（溢出事实独立：未溢出 = −1；只有水位达到 rim 才存在出口）。</summary>
	public int[] OutletCell { get; private set; } = Array.Empty<int>();

	/// <summary>从已保存的湖泊状态装配：逐字段原样赋值（含无溢口 NaN），不重跑水量平衡、不要求路由流域。
	/// LakeOfBasin 的原始洼地数 D 与湖数 L 是两个域，其长度不按 LakeCount 校验。</summary>
	internal static LakeState FromSaved(int lakeCount, int[] depressionIdOf, int[] basinIdOf, int[] lakeOfBasin,
		float[] surfaceElevationM, double[] areaKm2, double[] volumeKm3, float[] spillElevationM,
		int[] outletCell)
	{
		return new LakeState
		{
			LakeCount = lakeCount,
			DepressionIdOf = SavedWhole(depressionIdOf, nameof(depressionIdOf)),
			BasinIdOf = SavedCopy(basinIdOf, lakeCount, nameof(basinIdOf)),
			LakeOfBasin = SavedWhole(lakeOfBasin, nameof(lakeOfBasin)),
			SurfaceElevationM = SavedCopy(surfaceElevationM, lakeCount, nameof(surfaceElevationM)),
			AreaKm2 = SavedCopy(areaKm2, lakeCount, nameof(areaKm2)),
			VolumeKm3 = SavedCopy(volumeKm3, lakeCount, nameof(volumeKm3)),
			SpillElevationM = SavedCopy(spillElevationM, lakeCount, nameof(spillElevationM)),
			OutletCell = SavedCopy(outletCell, lakeCount, nameof(outletCell)),
		};
	}

	static int[] SavedWhole(int[] values, string name)
		=> values == null ? throw new ArgumentNullException(name) : (int[])values.Clone();

	static T[] SavedCopy<T>(T[] values, int length, string name)
	{
		if (values == null) throw new ArgumentNullException(name);
		if (values.Length != length)
			throw new ArgumentException($"{name} 长度 {values.Length} ≠ {length}", name);
		return (T[])values.Clone();
	}

	/// <summary>按实际格面积将留存水体积投影为湖面。</summary>
	internal void GenerateFromStorage(Ball ball, float[] heights, BasinGraph basins, double[] standingKm3)
	{
		GenerateGeometry(ball, heights, basins, standingKm3, ball.ExactCellAreasKm2, limitToSpill: false);
	}

	/// <summary>连接岁末湖面及本月实际出流的下游格。水文结算在原始洼底蓄水。</summary>
	internal int[] ConnectStoredWater(Ball ball, float[] heights, BasinGraph depressions, RiverNetwork rivers, float[] discharge)
	{
		var lakeAtCell = new int[DepressionIdOf.Length];
		Array.Fill(lakeAtCell, -1);
		for (int lake = 0; lake < LakeCount; lake++)
		{
			int bottom = depressions.Outlet[BasinIdOf[lake]];
			lakeAtCell[bottom] = lake;
			if (discharge[bottom] <= 0 || rivers.Downstream[bottom] < 0) continue;
			OutletCell[lake] = rivers.Downstream[bottom];
			SpillElevationM[lake] = (float)(heights[bottom] + MonthlySurfaceRouting.BankDepthM(ball, heights, rivers.Routing, bottom));
		}
		return lakeAtCell;
	}

	/// <summary>旧静态入口将流域年降水视为蓄水输入，湖面受溢出口限制。</summary>
	public void Generate(Ball ball, float[] rawHeightM, BasinGraph depressionBasins, float[] annualPrecipMm)
	{
		ArgumentNullException.ThrowIfNull(ball);
		ArgumentNullException.ThrowIfNull(annualPrecipMm);
		int count = ball.CellIds.Length;
		if (annualPrecipMm.Length != count) throw new ArgumentException("降水必须与网格等长");
		double area = SpatialScale.Of(ball).CellAreaKm2;
		var areas = Enumerable.Repeat(area, count).ToArray();
		double[] water = Array.ConvertAll(annualPrecipMm, value => value * area / 1e6);
		GenerateGeometry(ball, rawHeightM, depressionBasins, water, areas, limitToSpill: true);
	}

	void GenerateGeometry(Ball ball, float[] heights, BasinGraph basins,
		double[] cellWaterKm3, ReadOnlySpan<double> cellAreasKm2, bool limitToSpill)
	{
		ArgumentNullException.ThrowIfNull(heights);
		ArgumentNullException.ThrowIfNull(basins);
		if (heights.Length != ball.CellIds.Length || cellWaterKm3.Length != heights.Length)
			throw new ArgumentException("湖泊地形与水量必须与网格等长");
		DepressionIdOf = (int[])basins.BasinId.Clone();
		LakeOfBasin = new int[basins.BasinCount];
		Array.Fill(LakeOfBasin, -1);
		var basinIds = new List<int>();
		var levels = new List<float>();
		var areas = new List<double>();
		var volumes = new List<double>();
		var spills = new List<float>();
		var outlets = new List<int>();
		var members = new List<int>[basins.BasinCount];
		for (int cell = 0; cell < heights.Length; cell++)
		{
			int basin = basins.BasinId[cell];
			if (basin < 0 || basins.Kind[basin] != (int)BasinGraph.BasinKind.Endorheic) continue;
			(members[basin] ??= new List<int>()).Add(cell);
		}
		for (int basin = 0; basin < members.Length; basin++)
		{
			var cells = members[basin];
			if (cells == null) continue;
			double water = cells.Sum(cell => cellWaterKm3[cell]);
			if (water <= 0) continue;
			float rim = float.PositiveInfinity;
			int outlet = -1;
			foreach (int cell in cells)
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				if (basins.BasinId[neighbor] == basin || heights[neighbor] >= rim) continue;
				rim = heights[neighbor];
				outlet = neighbor;
			}
			cells.Sort((a, b) => heights[a].CompareTo(heights[b]));
			double area = 0, bedMoment = 0, level = heights[cells[0]];
			for (int i = 0; i < cells.Count; i++)
			{
				int cell = cells[i];
				area += cellAreasKm2[cell];
				bedMoment += cellAreasKm2[cell] * heights[cell];
				level = (water * 1000 + bedMoment) / area;
				if (i + 1 == cells.Count || level <= heights[cells[i + 1]]) break;
			}
			bool overflow = limitToSpill && level > rim;
			if (overflow) level = rim;
			// 用同一套几何复核两种输入，保持溢出裁剪后的湖面积与体积一致。
			double volume = 0, submergedArea = 0;
			foreach (int cell in cells)
			{
				if (heights[cell] >= level) continue;
				submergedArea += cellAreasKm2[cell];
				volume += (level - heights[cell]) * cellAreasKm2[cell] / 1000;
			}
			if (volume <= 0) continue;
			LakeOfBasin[basin] = basinIds.Count;
			basinIds.Add(basin);
			levels.Add((float)level);
			areas.Add(submergedArea);
			volumes.Add(volume);
			spills.Add(limitToSpill && float.IsFinite(rim) ? rim : float.NaN);
			outlets.Add(overflow ? outlet : -1);
		}
		LakeCount = basinIds.Count;
		BasinIdOf = basinIds.ToArray();
		SurfaceElevationM = levels.ToArray();
		AreaKm2 = areas.ToArray();
		VolumeKm3 = volumes.ToArray();
		SpillElevationM = spills.ToArray();
		OutletCell = outlets.ToArray();
	}
}
