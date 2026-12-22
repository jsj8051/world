using System;
using System.Collections.Generic;

namespace World.Data.Maps;

internal sealed class HydrologyRoutingSnapshot
{
	public bool UsedFill { get; }
	public SnapshotArray<float> RoutingHeightM { get; }
	public SnapshotArray<float> FillDepthM { get; }
	public int DepressionCount { get; }
	public double MaxFillDepthM { get; }
	public int FilledCellCount { get; }

	public HydrologyRoutingSnapshot(bool usedFill, IEnumerable<float> routingHeightM, IEnumerable<float> fillDepthM,
		int depressionCount, double maxFillDepthM, int filledCellCount)
	{
		UsedFill = usedFill;
		RoutingHeightM = new(MapStructure.Present(routingHeightM, "hydrology.rivers.routing.routingHeightM"));
		FillDepthM = new(MapStructure.Present(fillDepthM, "hydrology.rivers.routing.fillDepthM"));
		DepressionCount = depressionCount;
		MaxFillDepthM = maxFillDepthM;
		FilledCellCount = filledCellCount;
	}

	internal void Validate(int cellCount)
	{
		MapStructure.Require(!UsedFill, "hydrology.rivers.routing.usedFill", "Static river beds cannot use fill.");
		MapStructure.Length(RoutingHeightM.Count, cellCount, "hydrology.rivers.routing.routingHeightM");
		MapStructure.Length(FillDepthM.Count, cellCount, "hydrology.rivers.routing.fillDepthM");
		for (int i = 0; i < cellCount; i++)
		{
			MapStructure.Finite(RoutingHeightM[i], "hydrology.rivers.routing.routingHeightM", i);
			MapStructure.Finite(FillDepthM[i], "hydrology.rivers.routing.fillDepthM", i);
			MapStructure.Require(FillDepthM[i] == 0, "hydrology.rivers.routing.fillDepthM",
				"Static river beds cannot have fill depth.", index: i);
		}
		MapStructure.Require(DepressionCount >= 0, "hydrology.rivers.routing.depressionCount",
			"A depression count cannot be negative.");
		MapStructure.Finite(MaxFillDepthM, "hydrology.rivers.routing.maxFillDepthM");
		MapStructure.Require(MaxFillDepthM == 0, "hydrology.rivers.routing.maxFillDepthM",
			"Static river beds cannot have a maximum fill depth.");
		MapStructure.Require(FilledCellCount == 0, "hydrology.rivers.routing.filledCellCount",
			"Static river beds cannot have filled cells.");
	}
}

internal sealed class RiversSnapshot
{
	public SnapshotArray<int> Downstream { get; }
	public SnapshotArray<int> FlowAccum { get; }
	public SnapshotArray<double> FlowAccumKm2 { get; }
	public SnapshotArray<bool> IsRiver { get; }
	public int SinkCount { get; }
	public SnapshotArray<double> RunoffAccumKm3 { get; }
	public HydrologyRoutingSnapshot Routing { get; }
	public SnapshotArray<double> SeasonalRunoffKm3 { get; }

	public RiversSnapshot(IEnumerable<int> downstream, IEnumerable<int> flowAccum, IEnumerable<double> flowAccumKm2,
		IEnumerable<bool> isRiver, int sinkCount, IEnumerable<double> runoffAccumKm3,
		HydrologyRoutingSnapshot routing, IEnumerable<double> seasonalRunoffKm3)
	{
		Downstream = new(MapStructure.Present(downstream, "hydrology.rivers.downstream"));
		FlowAccum = new(MapStructure.Present(flowAccum, "hydrology.rivers.flowAccum"));
		FlowAccumKm2 = new(MapStructure.Present(flowAccumKm2, "hydrology.rivers.flowAccumKm2"));
		IsRiver = new(MapStructure.Present(isRiver, "hydrology.rivers.isRiver"));
		SinkCount = sinkCount;
		RunoffAccumKm3 = new(MapStructure.Present(runoffAccumKm3, "hydrology.rivers.runoffAccumKm3"));
		SeasonalRunoffKm3 = new(MapStructure.Present(seasonalRunoffKm3, "hydrology.rivers.seasonalRunoffKm3"));
		Routing = MapStructure.Present(routing, "hydrology.rivers.routing");
	}

	internal void Validate(int cellCount)
	{
		MapStructure.Length(SeasonalRunoffKm3.Count, cellCount, "hydrology.rivers.seasonalRunoffKm3");
		MapStructure.Length(Downstream.Count, cellCount, "hydrology.rivers.downstream");
		MapStructure.Length(FlowAccum.Count, cellCount, "hydrology.rivers.flowAccum");
		MapStructure.Length(FlowAccumKm2.Count, cellCount, "hydrology.rivers.flowAccumKm2");
		MapStructure.Length(IsRiver.Count, cellCount, "hydrology.rivers.isRiver");
		MapStructure.Length(RunoffAccumKm3.Count, cellCount, "hydrology.rivers.runoffAccumKm3");
		MapStructure.Require(SinkCount >= 0, "hydrology.rivers.sinkCount", "A sink count cannot be negative.");
		for (int i = 0; i < cellCount; i++)
		{
			MapStructure.Index(Downstream[i], cellCount, "hydrology.rivers.downstream", allowMissing: true, index: i);
			MapStructure.Require(FlowAccum[i] >= 0, "hydrology.rivers.flowAccum", "An upstream count cannot be negative.", index: i);
			MapStructure.Finite(FlowAccumKm2[i], "hydrology.rivers.flowAccumKm2", i);
			MapStructure.Require(FlowAccumKm2[i] >= 0, "hydrology.rivers.flowAccumKm2", "An upstream area cannot be negative.", index: i);
			MapStructure.Finite(RunoffAccumKm3[i], "hydrology.rivers.runoffAccumKm3", i);
			MapStructure.Require(RunoffAccumKm3[i] >= 0, "hydrology.rivers.runoffAccumKm3", "An accumulated volume cannot be negative.", index: i);
			MapStructure.Finite(SeasonalRunoffKm3[i], "hydrology.rivers.seasonalRunoffKm3", i);
			MapStructure.Require(Math.Abs(SeasonalRunoffKm3[i]) <= RunoffAccumKm3[i],
				"hydrology.rivers.seasonalRunoffKm3", "Seasonal amplitude exceeds annual runoff.", index: i);
		}
		MapStructure.Acyclic(Downstream, "hydrology.rivers.downstream");
		Routing.Validate(cellCount);
	}
}

internal sealed class RiverTopologySnapshot
{
	public SnapshotArray<int> DownstreamRiver { get; }
	public SnapshotArray<int> MainInflow { get; }
	public SnapshotArray<int> UpstreamCount { get; }
	public SnapshotArray<int> NodeKind { get; }
	public int RiverCellCount { get; }
	public int SourceCount { get; }
	public int ConfluenceCount { get; }
	public int OutletCount { get; }
	public SnapshotArray<int> Sources { get; }
	public SnapshotArray<int> Outlets { get; }

	public RiverTopologySnapshot(IEnumerable<int> downstreamRiver, IEnumerable<int> upstreamCount,
		IEnumerable<int> nodeKind, int riverCellCount, int sourceCount,
		int confluenceCount, int outletCount, IEnumerable<int> sources, IEnumerable<int> outlets, IEnumerable<int> mainInflow)
	{
		MainInflow = new(MapStructure.Present(mainInflow, "hydrology.riverTopology.mainInflow"));
		DownstreamRiver = new(MapStructure.Present(downstreamRiver, "hydrology.riverTopology.downstreamRiver"));
		UpstreamCount = new(MapStructure.Present(upstreamCount, "hydrology.riverTopology.upstreamCount"));
		NodeKind = new(MapStructure.Present(nodeKind, "hydrology.riverTopology.nodeKind"));
		RiverCellCount = riverCellCount;
		SourceCount = sourceCount;
		ConfluenceCount = confluenceCount;
		OutletCount = outletCount;
		Sources = new(MapStructure.Present(sources, "hydrology.riverTopology.sources"));
		Outlets = new(MapStructure.Present(outlets, "hydrology.riverTopology.outlets"));
	}

	internal void Validate(int cellCount)
	{
		MapStructure.Length(DownstreamRiver.Count, cellCount, "hydrology.riverTopology.downstreamRiver");
		MapStructure.Length(UpstreamCount.Count, cellCount, "hydrology.riverTopology.upstreamCount");
		MapStructure.Length(NodeKind.Count, cellCount, "hydrology.riverTopology.nodeKind");
		MapStructure.Require(RiverCellCount >= 0 && SourceCount >= 0 && ConfluenceCount >= 0 && OutletCount >= 0,
			"hydrology.riverTopology.counts", "Graph counts cannot be negative.");
		MapStructure.Length(Sources.Count, SourceCount, "hydrology.riverTopology.sources");
		MapStructure.Length(Outlets.Count, OutletCount, "hydrology.riverTopology.outlets");
		for (int i = 0; i < cellCount; i++)
		{
			MapStructure.Index(DownstreamRiver[i], cellCount, "hydrology.riverTopology.downstreamRiver",
				allowMissing: true, index: i);
			MapStructure.Require(UpstreamCount[i] >= 0, "hydrology.riverTopology.upstreamCount",
				"An upstream count cannot be negative.", index: i);
			MapStructure.Require(NodeKind[i] == -1 || NodeKind[i] is >= 0 and <= 4, "hydrology.riverTopology.nodeKind",
				"The node kind is outside the schema.", index: i);
		}
		MapStructure.Length(MainInflow.Count, cellCount, "hydrology.riverTopology.mainInflow");
		for (int i = 0; i < cellCount; i++)
		{
			int parent = MainInflow[i];
			MapStructure.Index(parent, cellCount, "hydrology.riverTopology.mainInflow", allowMissing: true, index: i);
			MapStructure.Require(parent < 0 ? UpstreamCount[i] == 0 : UpstreamCount[i] > 0 && DownstreamRiver[parent] == i,
				"hydrology.riverTopology.mainInflow", "Main inflow must be an upstream river.", index: i);
		}
		MapStructure.Acyclic(DownstreamRiver, "hydrology.riverTopology.downstreamRiver");
		for (int i = 0; i < Sources.Count; i++)
			MapStructure.Index(Sources[i], cellCount, "hydrology.riverTopology.sources", index: i);
		for (int i = 0; i < Outlets.Count; i++)
			MapStructure.Index(Outlets[i], cellCount, "hydrology.riverTopology.outlets", index: i);
	}
}

internal sealed class RiverLinesSnapshot
{
	public int SourceRes { get; }
	public SnapshotArray<int> PointOffsets { get; }
	public SnapshotArray<int> Cells { get; }
	public SnapshotArray<float> Points { get; }
	public SnapshotArray<int> LineOutlet { get; }

	public RiverLinesSnapshot(int sourceRes, IEnumerable<int> pointOffsets, IEnumerable<int> cells,
		IEnumerable<float> points, IEnumerable<int> lineOutlet)
	{
		SourceRes = sourceRes;
		PointOffsets = new(MapStructure.Present(pointOffsets, "hydrology.riverLines.pointOffsets"));
		Cells = new(MapStructure.Present(cells, "hydrology.riverLines.cells"));
		Points = new(MapStructure.Present(points, "hydrology.riverLines.points"));
		LineOutlet = new(MapStructure.Present(lineOutlet, "hydrology.riverLines.lineOutlet"));
	}

	internal void Validate(int cellCount, int resolution)
	{
		MapStructure.Require(SourceRes == resolution, "hydrology.riverLines.sourceRes",
			"Line geometry must belong to the map resolution.");
		MapStructure.Length(PointOffsets.Count, LineOutlet.Count + 1, "hydrology.riverLines.pointOffsets");
		MapStructure.Length(Points.Count, checked(Cells.Count * 3), "hydrology.riverLines.points");
		MapStructure.Require(PointOffsets.Count > 0 && PointOffsets[0] == 0, "hydrology.riverLines.pointOffsets",
			"Offsets must start at zero.");
		for (int i = 1; i < PointOffsets.Count; i++)
			MapStructure.Require(PointOffsets[i] >= PointOffsets[i - 1], "hydrology.riverLines.pointOffsets",
				"Offsets must be monotonic.", index: i);
		MapStructure.Require(PointOffsets[PointOffsets.Count - 1] == Cells.Count, "hydrology.riverLines.pointOffsets",
			"Offsets must end at the cell count.");
		for (int i = 0; i < Cells.Count; i++)
			MapStructure.Index(Cells[i], cellCount, "hydrology.riverLines.cells", index: i);
		for (int i = 0; i < LineOutlet.Count; i++)
			MapStructure.Index(LineOutlet[i], cellCount, "hydrology.riverLines.lineOutlet", index: i);
		for (int i = 0; i < Cells.Count; i++)
		{
			double x = Points[i * 3], y = Points[i * 3 + 1], z = Points[i * 3 + 2];
			MapStructure.Finite(x, "hydrology.riverLines.points", i);
			MapStructure.Finite(y, "hydrology.riverLines.points", i);
			MapStructure.Finite(z, "hydrology.riverLines.points", i);
			double norm = Math.Sqrt(x * x + y * y + z * z);
			MapStructure.Require(Math.Abs(norm - 1) <= 1e-4, "hydrology.riverLines.points",
				"Line points must be unit sphere directions.", index: i);
		}
	}
}

internal sealed class BasinsSnapshot
{
	public SnapshotArray<int> BasinId { get; }
	public SnapshotArray<int> TerminalCell { get; }
	public SnapshotArray<bool> TerminatesAtOcean { get; }
	public int BasinCount { get; }
	public SnapshotArray<int> Kind { get; }
	public SnapshotArray<int> Outlet { get; }
	public SnapshotArray<int> Area { get; }
	public SnapshotArray<double> AreaKm2 { get; }
	public int OceanBasinCount { get; }
	public int EndorheicBasinCount { get; }

	public BasinsSnapshot(IEnumerable<int> basinId, IEnumerable<int> terminalCell, IEnumerable<bool> terminatesAtOcean,
		int basinCount, IEnumerable<int> kind, IEnumerable<int> outlet, IEnumerable<int> area,
		IEnumerable<double> areaKm2, int oceanBasinCount, int endorheicBasinCount)
	{
		BasinId = new(MapStructure.Present(basinId, "hydrology.basins.basinId"));
		TerminalCell = new(MapStructure.Present(terminalCell, "hydrology.basins.terminalCell"));
		TerminatesAtOcean = new(MapStructure.Present(terminatesAtOcean, "hydrology.basins.terminatesAtOcean"));
		BasinCount = basinCount;
		Kind = new(MapStructure.Present(kind, "hydrology.basins.kind"));
		Outlet = new(MapStructure.Present(outlet, "hydrology.basins.outlet"));
		Area = new(MapStructure.Present(area, "hydrology.basins.area"));
		AreaKm2 = new(MapStructure.Present(areaKm2, "hydrology.basins.areaKm2"));
		OceanBasinCount = oceanBasinCount;
		EndorheicBasinCount = endorheicBasinCount;
	}

	internal void Validate(int cellCount)
	{
		MapStructure.Length(BasinId.Count, cellCount, "hydrology.basins.basinId");
		MapStructure.Length(TerminalCell.Count, cellCount, "hydrology.basins.terminalCell");
		MapStructure.Length(TerminatesAtOcean.Count, cellCount, "hydrology.basins.terminatesAtOcean");
		MapStructure.Length(Kind.Count, BasinCount, "hydrology.basins.kind");
		MapStructure.Length(Outlet.Count, BasinCount, "hydrology.basins.outlet");
		MapStructure.Length(Area.Count, BasinCount, "hydrology.basins.area");
		MapStructure.Length(AreaKm2.Count, BasinCount, "hydrology.basins.areaKm2");
		MapStructure.Require(OceanBasinCount >= 0 && EndorheicBasinCount >= 0, "hydrology.basins.counts",
			"Basin counts cannot be negative.");
		int ocean = 0, endorheic = 0;
		for (int i = 0; i < cellCount; i++)
		{
			MapStructure.Index(BasinId[i], BasinCount, "hydrology.basins.basinId", allowMissing: true, index: i);
			MapStructure.Index(TerminalCell[i], cellCount, "hydrology.basins.terminalCell", allowMissing: true, index: i);
		}
		for (int i = 0; i < BasinCount; i++)
		{
			MapStructure.Require(Kind[i] is 0 or 1, "hydrology.basins.kind", "The basin kind is outside the schema.", index: i);
			if (Kind[i] == 0) ocean++; else endorheic++;
			MapStructure.Index(Outlet[i], cellCount, "hydrology.basins.outlet", index: i);
			MapStructure.Require(Area[i] >= 0, "hydrology.basins.area", "A basin area cannot be negative.", index: i);
			MapStructure.Finite(AreaKm2[i], "hydrology.basins.areaKm2", i);
			MapStructure.Require(AreaKm2[i] >= 0, "hydrology.basins.areaKm2", "A basin area cannot be negative.", index: i);
		}
		MapStructure.Require(ocean == OceanBasinCount && endorheic == EndorheicBasinCount, "hydrology.basins.counts",
			"Basin kind counts must match their table.");
	}
}

internal sealed class LakesSnapshot
{
	public int LakeCount { get; }
	public SnapshotArray<int> BasinIdOf { get; }
	public SnapshotArray<int> LakeOfBasin { get; }
	public SnapshotArray<float> SurfaceElevationM { get; }
	public SnapshotArray<double> AreaKm2 { get; }
	public SnapshotArray<double> VolumeKm3 { get; }
	public SnapshotArray<float> SpillElevationM { get; }
	public SnapshotArray<int> OutletCell { get; }

	public LakesSnapshot(int lakeCount, IEnumerable<int> basinIdOf,
		IEnumerable<int> lakeOfBasin, IEnumerable<float> surfaceElevationM, IEnumerable<double> areaKm2,
		IEnumerable<double> volumeKm3, IEnumerable<float> spillElevationM, IEnumerable<int> outletCell)
	{
		LakeCount = lakeCount;
		BasinIdOf = new(MapStructure.Present(basinIdOf, "hydrology.lakes.basinIdOf"));
		LakeOfBasin = new(MapStructure.Present(lakeOfBasin, "hydrology.lakes.lakeOfBasin"));
		SurfaceElevationM = new(MapStructure.Present(surfaceElevationM, "hydrology.lakes.surfaceElevationM"));
		AreaKm2 = new(MapStructure.Present(areaKm2, "hydrology.lakes.areaKm2"));
		VolumeKm3 = new(MapStructure.Present(volumeKm3, "hydrology.lakes.volumeKm3"));
		SpillElevationM = new(MapStructure.Present(spillElevationM, "hydrology.lakes.spillElevationM"));
		OutletCell = new(MapStructure.Present(outletCell, "hydrology.lakes.outletCell"));
	}

	internal void Validate(int cellCount, int basinCount)
	{
		int lakes = LakeCount;
		MapStructure.Length(LakeOfBasin.Count, basinCount, "hydrology.lakes.lakeOfBasin");
		MapStructure.Require(LakeCount >= 0, "hydrology.lakes.lakeCount", "A lake count cannot be negative.");
		MapStructure.Length(BasinIdOf.Count, lakes, "hydrology.lakes.basinIdOf");
		MapStructure.Length(SurfaceElevationM.Count, lakes, "hydrology.lakes.surfaceElevationM");
		MapStructure.Length(AreaKm2.Count, lakes, "hydrology.lakes.areaKm2");
		MapStructure.Length(VolumeKm3.Count, lakes, "hydrology.lakes.volumeKm3");
		MapStructure.Length(SpillElevationM.Count, lakes, "hydrology.lakes.spillElevationM");
		MapStructure.Length(OutletCell.Count, lakes, "hydrology.lakes.outletCell");
		for (int lake = 0; lake < lakes; lake++)
		{
			MapStructure.Require(BasinIdOf[lake] >= 0 && BasinIdOf[lake] < basinCount, "hydrology.lakes.basinIdOf",
				"A lake must reference an existing basin.", MapIssueCode.InvalidReference, lake);
			MapStructure.Require(LakeOfBasin[BasinIdOf[lake]] == lake, "hydrology.lakes.lakeOfBasin",
				"The lake/basin inverse mapping is inconsistent.", MapIssueCode.InvalidReference, lake);
			MapStructure.Finite(SurfaceElevationM[lake], "hydrology.lakes.surfaceElevationM", lake);
			MapStructure.Finite(AreaKm2[lake], "hydrology.lakes.areaKm2", lake);
			MapStructure.Require(AreaKm2[lake] >= 0, "hydrology.lakes.areaKm2", "A lake area cannot be negative.", index: lake);
			MapStructure.Finite(VolumeKm3[lake], "hydrology.lakes.volumeKm3", lake);
			MapStructure.Require(VolumeKm3[lake] >= 0, "hydrology.lakes.volumeKm3", "A lake volume cannot be negative.", index: lake);
			// A closed basin has no rim; the producer stores NaN there and the snapshot keeps it.
			MapStructure.Require(!float.IsInfinity(SpillElevationM[lake]), "hydrology.lakes.spillElevationM",
				"An infinite spill elevation is not part of the schema.", index: lake);
			MapStructure.Index(OutletCell[lake], cellCount, "hydrology.lakes.outletCell", allowMissing: true, index: lake);
		}
		for (int basin = 0; basin < basinCount; basin++)
		{
			int lake = LakeOfBasin[basin];
			MapStructure.Require(lake == -1 || (lake >= 0 && lake < lakes), "hydrology.lakes.lakeOfBasin",
				"A basin lake reference is out of range.", MapIssueCode.InvalidReference, basin);
			if (lake >= 0)
				MapStructure.Require(BasinIdOf[lake] == basin, "hydrology.lakes.lakeOfBasin",
					"The basin/lake inverse mapping is inconsistent.", MapIssueCode.InvalidReference, basin);
		}
	}
}

internal sealed class WaterSystemSnapshot
{
	public int NodeCount { get; }
	public SnapshotArray<int> KindOf { get; }
	public SnapshotArray<int> RefOf { get; }
	public SnapshotArray<int> Next { get; }
	public SnapshotArray<int> ViaCell { get; }
	public SnapshotArray<int> NodeOfRiverCell { get; }
	public SnapshotArray<int> NodeOfLake { get; }
	public int OceanNode { get; }
	public int RiverCount { get; }
	public int LakeNodeCount { get; }
	public int SinkCount { get; }

	public WaterSystemSnapshot(int nodeCount, IEnumerable<int> kindOf, IEnumerable<int> refOf, IEnumerable<int> next,
		IEnumerable<int> viaCell, IEnumerable<int> nodeOfRiverCell, IEnumerable<int> nodeOfLake, int oceanNode,
		int riverCount, int lakeNodeCount, int sinkCount)
	{
		NodeCount = nodeCount;
		KindOf = new(MapStructure.Present(kindOf, "hydrology.waterSystem.kindOf"));
		RefOf = new(MapStructure.Present(refOf, "hydrology.waterSystem.refOf"));
		Next = new(MapStructure.Present(next, "hydrology.waterSystem.next"));
		ViaCell = new(MapStructure.Present(viaCell, "hydrology.waterSystem.viaCell"));
		NodeOfRiverCell = new(MapStructure.Present(nodeOfRiverCell, "hydrology.waterSystem.nodeOfRiverCell"));
		NodeOfLake = new(MapStructure.Present(nodeOfLake, "hydrology.waterSystem.nodeOfLake"));
		OceanNode = oceanNode;
		RiverCount = riverCount;
		LakeNodeCount = lakeNodeCount;
		SinkCount = sinkCount;
	}

	internal void Validate(int cellCount, int lakeCount, int basinCount)
	{
		MapStructure.Length(KindOf.Count, NodeCount, "hydrology.waterSystem.kindOf");
		MapStructure.Length(RefOf.Count, NodeCount, "hydrology.waterSystem.refOf");
		MapStructure.Length(Next.Count, NodeCount, "hydrology.waterSystem.next");
		MapStructure.Length(ViaCell.Count, NodeCount, "hydrology.waterSystem.viaCell");
		MapStructure.Length(NodeOfRiverCell.Count, cellCount, "hydrology.waterSystem.nodeOfRiverCell");
		MapStructure.Length(NodeOfLake.Count, lakeCount, "hydrology.waterSystem.nodeOfLake");
		MapStructure.Require(RiverCount >= 0 && LakeNodeCount >= 0 && SinkCount >= 0, "hydrology.waterSystem.counts",
			"Water-system counts cannot be negative.");
		MapStructure.Require(OceanNode == -1 || (OceanNode >= 0 && OceanNode < NodeCount), "hydrology.waterSystem.oceanNode",
			"The ocean node is out of range.", MapIssueCode.InvalidReference);
		int rivers = 0, lakes = 0, sinks = 0, oceans = 0;
		for (int node = 0; node < NodeCount; node++)
		{
			int kind = KindOf[node];
			MapStructure.Require(kind is >= 0 and <= 3, "hydrology.waterSystem.kindOf", "The node kind is outside the schema.", index: node);
			switch (kind)
			{
				case 0: rivers++; MapStructure.Index(RefOf[node], cellCount, "hydrology.waterSystem.refOf", index: node); break;
				case 1: lakes++; MapStructure.Index(RefOf[node], lakeCount, "hydrology.waterSystem.refOf", index: node); break;
				case 2:
					oceans++;
					MapStructure.Require(RefOf[node] == -1, "hydrology.waterSystem.refOf", "An ocean node reference must be -1.", index: node);
					break;
				default:
					sinks++;
					// 内流终点引用所属流域。
					MapStructure.Index(RefOf[node], basinCount, "hydrology.waterSystem.refOf", index: node);
					break;
			}
			MapStructure.Index(Next[node], NodeCount, "hydrology.waterSystem.next", allowMissing: true, index: node);
			MapStructure.Index(ViaCell[node], cellCount, "hydrology.waterSystem.viaCell", allowMissing: true, index: node);
		}
		MapStructure.Acyclic(Next, "hydrology.waterSystem.next");
		MapStructure.Require(rivers == RiverCount && lakes == LakeNodeCount && sinks == SinkCount,
			"hydrology.waterSystem.counts", "Water-system kind counts must match their node table.");
		MapStructure.Require(oceans == (OceanNode < 0 ? 0 : 1) && rivers + lakes + sinks + oceans == NodeCount,
			"hydrology.waterSystem.counts", "Ocean nodes and total node count must agree.");
		if (OceanNode >= 0) MapStructure.Require(KindOf[OceanNode] == 2, "hydrology.waterSystem.oceanNode",
			"The ocean node must have the ocean kind.", MapIssueCode.InvalidReference, OceanNode);
		for (int cell = 0; cell < cellCount; cell++)
			MapStructure.Index(NodeOfRiverCell[cell], NodeCount, "hydrology.waterSystem.nodeOfRiverCell", allowMissing: true, index: cell);
		for (int lake = 0; lake < lakeCount; lake++)
			MapStructure.Index(NodeOfLake[lake], NodeCount, "hydrology.waterSystem.nodeOfLake", allowMissing: true, index: lake);
	}
}

internal sealed class HydrologySnapshot
{
	public RiversSnapshot Rivers { get; }
	public RiverTopologySnapshot RiverTopology { get; }
	public RiverLinesSnapshot RiverLines { get; }
	public BasinsSnapshot Basins { get; }
	public LakesSnapshot Lakes { get; }
	public WaterSystemSnapshot WaterSystem { get; }

	public HydrologySnapshot(RiversSnapshot rivers, RiverTopologySnapshot riverTopology, RiverLinesSnapshot riverLines,
		BasinsSnapshot basins, LakesSnapshot lakes, WaterSystemSnapshot waterSystem)
	{
		Rivers = MapStructure.Present(rivers, "hydrology.rivers");
		RiverTopology = MapStructure.Present(riverTopology, "hydrology.riverTopology");
		RiverLines = MapStructure.Present(riverLines, "hydrology.riverLines");
		Basins = MapStructure.Present(basins, "hydrology.basins");
		Lakes = MapStructure.Present(lakes, "hydrology.lakes");
		WaterSystem = MapStructure.Present(waterSystem, "hydrology.waterSystem");
	}

	public void Validate(int cellCount, int resolution)
	{
		Rivers.Validate(cellCount);
		RiverTopology.Validate(cellCount);
		RiverLines.Validate(cellCount, resolution);
		ValidateRiverNodes(cellCount);
		ValidateRiverSections(cellCount);
		Basins.Validate(cellCount);
		Lakes.Validate(cellCount, Basins.BasinCount);
		WaterSystem.Validate(cellCount, Lakes.LakeCount, Basins.BasinCount);
		ValidateWaterReferences(cellCount);
	}

	void ValidateWaterReferences(int cellCount)
	{
		const string riverField = "hydrology.waterSystem.nodeOfRiverCell";
		const string lakeField = "hydrology.waterSystem.nodeOfLake";
		var system = WaterSystem;
		for (int cell = 0; cell < cellCount; cell++)
		{
			int node = system.NodeOfRiverCell[cell];
			int downstream = RiverTopology.DownstreamRiver[cell];
			bool valid = Rivers.IsRiver[cell]
				? node >= 0 && system.KindOf[node] == 0
					&& (downstream < 0 ? system.RefOf[node] == cell : system.NodeOfRiverCell[downstream] == node)
				: node == -1 && downstream == -1;
			MapStructure.Require(valid, riverField, "River cells must reference their outlet's river node.",
				MapIssueCode.InvalidReference, cell);
		}
		for (int lake = 0; lake < Lakes.LakeCount; lake++)
		{
			int node = system.NodeOfLake[lake];
			MapStructure.Require(node >= 0 && system.KindOf[node] == 1 && system.RefOf[node] == lake,
				lakeField, "Lake and water node references must be reciprocal.", MapIssueCode.InvalidReference, lake);
		}
		for (int node = 0; node < system.NodeCount; node++)
		{
			int item = system.RefOf[node];
			if (system.KindOf[node] == 0)
				MapStructure.Require(system.NodeOfRiverCell[item] == node && RiverTopology.DownstreamRiver[item] < 0,
					riverField, "River node must reference its own outlet.", MapIssueCode.InvalidReference, item);
			if (system.KindOf[node] == 1)
				MapStructure.Require(system.NodeOfLake[item] == node, lakeField,
					"Duplicate or missing lake node.", MapIssueCode.InvalidReference, item);
		}
	}

	void ValidateRiverNodes(int cellCount)
	{
		const string field = "hydrology.riverTopology";
		var graph = RiverTopology;
		var incoming = new int[cellCount];
		var sources = new HashSet<int>(graph.Sources);
		var outlets = new HashSet<int>(graph.Outlets);
		MapStructure.Require(sources.Count == graph.SourceCount && outlets.Count == graph.OutletCount,
			field, "River sources and outlets must be unique.");
		for (int i = 0; i < cellCount; i++)
			if (graph.DownstreamRiver[i] >= 0) incoming[graph.DownstreamRiver[i]]++;
		int count = 0;
		for (int i = 0; i < cellCount; i++)
		{
			bool river = Rivers.IsRiver[i];
			if (river) count++;
			MapStructure.Require(graph.UpstreamCount[i] == incoming[i]
				&& sources.Contains(i) == (river && incoming[i] == 0)
				&& outlets.Contains(i) == (river && graph.DownstreamRiver[i] < 0),
				field, "River nodes must match the directed edges.", index: i);
		}
		MapStructure.Length(graph.RiverCellCount, count, field);
	}

	void ValidateRiverSections(int cellCount)
	{
		const string field = "hydrology.riverLines";
		var graph = RiverTopology;
		var lines = RiverLines;
		var covered = new bool[cellCount];
		for (int line = 0; line < lines.LineOutlet.Count; line++)
		{
			int start = lines.PointOffsets[line], end = lines.PointOffsets[line + 1] - 1;
			MapStructure.Require(start <= end && lines.Cells[end] == lines.LineOutlet[line],
				field, "A section must end at its declared outlet.", index: line);
			for (int k = start; k <= end; k++)
			{
				int cell = lines.Cells[k];
				bool junction = graph.UpstreamCount[cell] > 1;
				bool outlet = graph.DownstreamRiver[cell] < 0;
				MapStructure.Require(Rivers.IsRiver[cell]
					&& (k != start || graph.UpstreamCount[cell] != 1)
					&& (k == start || k == end || !junction)
					&& (k == end ? outlet || junction && k > start : graph.DownstreamRiver[cell] == lines.Cells[k + 1]),
					field, "Sections must follow the river and split at junctions.", index: k);
				// 支流共用汇流点。只有从汇流点出发的那一段负责覆盖它。
				if (k == end && junction && k > start) continue;
				MapStructure.Require(!covered[cell], field, "Duplicate river section.", index: k);
				covered[cell] = true;
			}
		}
		MapStructure.Require(Rivers.IsRiver.AsSpan().SequenceEqual(covered), field, "Missing river section.");
	}
}
