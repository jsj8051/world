using System;
using System.Collections.Generic;
using Godot;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 一次完整地图生成或导入发布的只读快照，供展示、查询和导出。
/// 装配时检查所需事实存在，逐格数组与 <c>Ball.CellIds</c> 对齐。
/// </summary>
public sealed class WorldFacts
{
	/// <summary>球壳数据层（所有逐格数组的下标就是它的 <c>CellIds</c> 序）。</summary>
	public Ball Ball { get; }

	/// <summary>本次生成的选择和参数。导入地图没有生成记录。</summary>
	public WorldGenerationSettings Generation { get; }
	/// <summary>当前实际使用的环流。导入时由查看方指定，不能推断生成时的选择。</summary>
	public AlgorithmChoice CirculationAlgorithm => _overlays.Algorithm;
	public EnvironmentRules Rules { get; }

	/// <summary>逐格板块号（全球覆盖，格恒有归属）。</summary>
	public ReadOnlyColumn<int> PlateOfCell { get; }

	/// <summary>板块表（欧拉矢量 / 密度）。</summary>
	public ReadOnlyColumn<Plate> Plates { get; }

	/// <summary>逐格壳型与陆壳省（壳型唯一真源）。</summary>
	public CrustField Crust { get; }

	/// <summary>板块边界集（共享边 + 板块对 + 逐格关联）。</summary>
	public PlateBoundarySet PlateBoundaries { get; }

	/// <summary>板块边界场（逐边运动 / 类型 / 两侧角色）。</summary>
	public PlateBoundaryFields BoundaryFields { get; }

	/// <summary>逐通道构造影响场（地形与地图共用）。</summary>
	public TectonicInfluenceSet Tectonic { get; }

	/// <summary>河床和地貌网格的连续几何坐标。环境判断读取 EnvironmentByCell。</summary>
	public ReadOnlyColumn<float> HeightM { get; }

	/// <summary>最终陆海掩码（<c>HeightM &gt; SeaLevelM</c>）。</summary>
	public ReadOnlyColumn<bool> FinalLand { get; }

	/// <summary>本世界使用的海平面（米）：陆海判据与导出清单的唯一来源。</summary>
	public float SeaLevelM { get; }

	/// <summary>陆占比 ∈[0,1]（格 + 6 邻居陆占比）。</summary>
	public ReadOnlyColumn<float> FinalLandFraction { get; }

	/// <summary>陆块归属（海格 = −1）。</summary>
	public ReadOnlyColumn<int> FinalLandmassId { get; }

	public int FinalLandmassCount { get; }

	/// <summary>陆格离海跳数（海格 = 0）。</summary>
	public ReadOnlyColumn<int> FinalDistToCoast { get; }

	/// <summary>海格离岸跳数（陆格 = 0）。</summary>
	public ReadOnlyColumn<int> FinalDistToLand { get; }

	/// <summary>新地图的地貌、海拔等级、温度等级、降水等级和柯本气候分区。</summary>
	public IReadOnlyList<CellEnvironment> EnvironmentByCell { get; }
	internal CirculationSettings Circulation => _overlays.Settings;
	readonly ICirculation _overlays;

	public WindField Wind => _overlays.Wind;
	OceanCurrentModel Currents => _overlays.Ocean;
	public ReadOnlyColumn<Vector3> OceanCurrentDirection => Currents.Direction;
	public ReadOnlyColumn<float> OceanCurrentWarmth => Currents.Warmth;
	public ReadOnlyColumn<float> OceanCurrentStrength => Currents.Strength;

	// ③ 水文：多字段的图 / 状态对象按其自身取数，不在此逐字段展开。

	/// <summary>河网（汇流 / 河格）。</summary>
	public RiverNetwork Rivers { get; }

	/// <summary>河网图（水文事实）。</summary>
	public RiverGraph RiverTopology { get; }

	/// <summary>连续河线（图的表达，不改图）。</summary>
	public RiverGeometry RiverLines { get; }

	/// <summary>流域拓扑（不判湖）。</summary>
	public BasinGraph Basins { get; }

	/// <summary>湖泊及其流域归属。</summary>
	public LakeState Lakes { get; }

	/// <summary>最终地表类型与相对水面高差，独立于气候分类。</summary>
	public SurfaceMap Surface { get; }

	/// <summary>水系拓扑（组合层）。</summary>
	public WaterTopology WaterSystem { get; }

	/// <summary>世界事实的 nearest / distance 查询基础设施。</summary>
	public FinalSpatialIndex SpatialIndex { get; }
	public IReadOnlyList<WaterAccess> WaterAccessByCell { get; }

	// 表层和群系必须在发布前准备齐全，这里只校验和装配。
	internal WorldFacts(Ball ball, PlateFacts plate, TectonicInfluenceSet tectonic, EnvironmentView environment,
		FinalQueries queries, ICirculation circulation, EnvironmentRules rules, WorldGenerationSettings generation = null)
	{
		Generation = generation;
		Rules = Present(rules, "环境查询规则");
		Ball = Present(ball, "网格");
		Present(plate, "板块");
		Present(queries, "空间索引与淡水查询");
		Surface = Present(queries.Surface, "地表");
		var terrain = Surface.Terrain;
		var hydrology = queries.Hydrology;
		EnvironmentByCell = Present(environment, "逐格环境");
		_overlays = Present(circulation, "环流查询");
		Tectonic = Present(tectonic, "构造影响场");
		if (plate.Grid != ball || terrain.Grid != ball || Tectonic.Source != plate.Boundaries
			|| environment.Terrain.Geometry != terrain || circulation.Terrain != environment.Terrain
			|| circulation.Climate != environment.Climate)
			throw new InvalidOperationException("网格、板块、构造、地形、环境或环流来源不一致");
		if (hydrology.Climate != environment.Climate)
			throw new InvalidOperationException("水文依赖的气候来源与逐格环境不一致");
		if (!environment.Surface.HasSameSource(Surface))
			throw new InvalidOperationException("柯本分类依赖的地表或湖面来源不一致");
		if (generation != null)
		{
			var selected = generation.Algorithms;
			if (selected.Climate != environment.Climate.Inputs?.Algorithm || selected.Circulation != circulation.Algorithm)
				throw new InvalidOperationException("气候或环流来源与已绑定的生成选择不一致");
			if (selected.Routing != hydrology.Rivers.Source.Routing?.Method || selected.Runoff != hydrology.Rivers.Source.Rule)
				throw new InvalidOperationException("水文选路或径流来源与已绑定的生成选择不一致");
		}
		if (environment.Climate.Circulation != circulation.Settings)
			throw new InvalidOperationException("环流设置与气候来源不一致");
		SeaLevelM = Surface.SeaLevelM;
		int n = Ball.CellIds.Length;
		if (!float.IsFinite(SeaLevelM) || !float.IsFinite(ball.Radius) || ball.Radius <= 0
			|| terrain.FinalLandmassCount < 0 || terrain.FinalLandmassCount > n
			|| !(Circulation.Spin is >= -2 and <= 2 && Circulation.Tilt is >= -90 and <= 90))
			throw new InvalidOperationException("地形、网格或环流参数超出范围");

		PlateOfCell = Aligned(plate.PlateOfCell, n, nameof(PlateOfCell));
		Plates = Present(plate.Plates, nameof(Plates));
		Crust = Present(plate.Crust, "壳型场");
		if (Crust.Type.Length != n)
			throw new InvalidOperationException($"世界事实 壳型场 格数 {Crust.Type.Length} ≠ {n}");
		PlateBoundaries = Present(plate.Boundaries, "板块边界集");
		BoundaryFields = Present(plate.Boundary, "板块边界场");
		if (PlateBoundaries.PlateCount != Plates.Length)
			throw new InvalidOperationException("板块边界与板块数量不一致");
		if (PlateBoundaries.CellEdgeStart.Length != n + 1)
			throw new InvalidOperationException(
				$"世界事实 板块边界集 关联表长度 {PlateBoundaries.CellEdgeStart.Length} ≠ 格数+1 {n + 1}");
		int edges = PlateBoundaries.Edges.Length;
		Aligned(BoundaryFields.EdgeMotion, edges, "边界运动");
		Aligned(BoundaryFields.EdgeKind, edges, "边界类型");
		Aligned(BoundaryFields.EdgeRoleA, edges, "边界 A 侧角色");
		Aligned(BoundaryFields.EdgeRoleB, edges, "边界 B 侧角色");
		foreach (var channel in Enum.GetValues<TectonicChannel>())
		{
			var field = Tectonic.Get(channel);
			if (field.Sources.Length > 0) Aligned(field.SourceIndex, n, "构造影响来源");
		}

		HeightM = Aligned(terrain.HeightM, n, nameof(HeightM));
		FinalLand = Aligned(terrain.FinalLand, n, nameof(FinalLand));
		FinalLandFraction = Aligned(terrain.FinalLandFraction, n, nameof(FinalLandFraction));
		FinalLandmassId = Aligned(terrain.FinalLandmassId, n, nameof(FinalLandmassId));
		FinalLandmassCount = terrain.FinalLandmassCount;
		FinalDistToCoast = Aligned(terrain.FinalDistToCoast, n, nameof(FinalDistToCoast));
		FinalDistToLand = Aligned(terrain.FinalDistToLand, n, nameof(FinalDistToLand));

		if (environment.Count != n || Surface.Count != n)
			throw new InvalidOperationException("地表和逐格环境必须与世界网格对齐");

		Rivers = Present(hydrology.Rivers, "河网");
		RiverTopology = Present(hydrology.RiverTopology, "河网图");
		RiverLines = Present(hydrology.RiverLines, "连续河线");
		Basins = Present(hydrology.Basins, "流域拓扑");
		Lakes = Present(hydrology.Lakes, "湖泊状态");
		WaterSystem = Present(hydrology.WaterSystem, "水系拓扑");

		SpatialIndex = Present(queries.Index, "空间索引");
		WaterAccessByCell = Aligned(queries.WaterAccess, n, "淡水可达性");
		Aligned(Rivers.FlowAccum, n, "汇流格数");
		Aligned(Rivers.FlowAccumKm2, n, "汇水面积");
		Aligned(RiverTopology.MainInflow, n, "主入流");
		Aligned(RiverTopology.DownstreamRiver, n, "下游河格");
		Aligned(RiverTopology.NodeKind, n, "河格类型");
		Aligned(RiverTopology.UpstreamCount, n, "上游数量");
		Aligned(Basins.BasinId, n, "流域编号");
		Aligned(Basins.TerminalCell, n, "流域终点");
		Aligned(WaterSystem.NodeOfRiverCell, n, "河格水系");
		if (RiverLines.SourceRes != ball.Res || RiverLines.LineCells.Count != RiverLines.Lines.Count
			|| RiverLines.LineOutlet.Count != RiverLines.Lines.Count)
			throw new InvalidOperationException("河段格序列、顶点和出口不匹配");
		for (int i = 0; i < RiverLines.Lines.Count; i++)
			if (RiverLines.LineCells[i].Length != RiverLines.Lines[i].Length
				|| (uint)RiverLines.LineOutlet[i] >= n)
				throw new InvalidOperationException($"河段 {i} 顶点数或出口非法");
	}

	static ReadOnlyColumn<T> Aligned<T>(ReadOnlyColumn<T> field, int cellCount, string name)
	{
		if (field == null) throw new InvalidOperationException($"世界事实缺 {name}：对应阶段未产出");
		if (field.Length != cellCount)
			throw new InvalidOperationException($"世界事实 {name} 长度 {field.Length} ≠ 格数 {cellCount}");
		return field;
	}

	static T Present<T>(T value, string name) where T : class
		=> value ?? throw new InvalidOperationException($"世界事实缺 {name}：对应阶段未产出");
}
