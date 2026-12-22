using System;
using System.Collections.Generic;
using System.Linq;
using World.Data;
using World.Data.Maps;

namespace World.Logic;

/// <summary>
/// 从一次已发布的世界事实捕获独立地图结果（导出用）：共享冻结列，转换组合字段，不跑任何生成阶段。
/// 产出清单只有头信息；完整数据块目录由 <c>MapPackageWriter</c> 生成后校验。
/// </summary>
internal static class GeographySnapshotCapture
{
	internal static GeographySnapshot Capture(WorldFacts facts, Guid mapId, string title, string description,
		DateTimeOffset createdUtc, string producerVersion)
	{
		if (facts == null) throw new ArgumentNullException(nameof(facts));
		var manifest = new GeographyManifest(
			GeographyManifest.CurrentFormat, GeographyManifest.CurrentSchemaVersion,
			mapId, title, description,
			createdUtc.ToUniversalTime(), producerVersion, facts.Ball.Res, facts.Ball.CellIds.Length,
			PlanetGeometry.PhysicalRadiusKm, facts.Ball.Radius, facts.SeaLevelM, GeographyManifest.MonthsPerYear, Array.Empty<MapBlockDescriptor>());
		var tectonics = CaptureTectonics(facts);
		var surface = new SurfaceSnapshot(tectonics.Crust.Type, tectonics.Plates.Select(plate => plate.Omega));
		var terrain = new TerrainSnapshot(facts.HeightM, facts.FinalLand, facts.FinalLandFraction, facts.FinalLandmassId,
			facts.FinalLandmassCount, facts.FinalDistToCoast, facts.FinalDistToLand);
		var index = facts.SpatialIndex;
		var cells = new SnapshotArray<CellEnvironment>(facts.EnvironmentByCell.Count, destination =>
		{
			for (int i = 0; i < destination.Length; i++) destination[i] = facts.EnvironmentByCell[i];
		});
		return new GeographySnapshot(manifest, new GridSnapshot(facts.Ball.CellIds), terrain, surface, tectonics,
			new EnvironmentSnapshot(cells, facts.Circulation),
			CaptureHydrology(facts, terrain),
			new QueryIndexSnapshot(index.NearestLandmassId, index.NearestLandmassDistHops, index.NearestRiverCell, index.NearestRiverDistHops));
	}

	static TectonicsSnapshot CaptureTectonics(WorldFacts facts)
	{
		var plates = facts.Plates.Select(plate => new PlateSnapshot(plate.PlateId, plate.SeedTheta, plate.SeedPhi,
			new Float3Snapshot(plate.Omega.X, plate.Omega.Y, plate.Omega.Z), plate.Density));
		var provinces = facts.Crust.Provinces.Select(p =>
			new CrustProvinceSnapshot(p.Id, p.Type, p.SeedCell, p.SeedPlateId, p.CellCount));
		var crust = new CrustSnapshot(facts.Crust.Type, facts.Crust.ProvinceId, provinces);
		var boundaries = facts.PlateBoundaries;
		var edges = boundaries.Edges.Select(e => new BoundaryEdgeSnapshot(e.CellA, e.CellB, e.PlateA, e.PlateB));
		var pairs = boundaries.Pairs.Select(p =>
			new BoundaryPairSnapshot(p.PlateA, p.PlateB, p.EdgeStart, p.EdgeCount));
		var boundaryFields = facts.BoundaryFields;
		var fields = new BoundaryFieldsSnapshot(boundaryFields.EdgeMotion, boundaryFields.EdgeKind,
			boundaryFields.EdgeRoleA, boundaryFields.EdgeRoleB);
		var finalBoundary = CaptureStaticBoundaries(facts);
		var channels = new List<TectonicInfluenceSnapshot>();
		foreach (TectonicChannel channel in Enum.GetValues<TectonicChannel>())
		{
			TectonicInfluenceField field = facts.Tectonic.Get(channel);
			var sources = field.Sources.Select(s =>
				new TectonicSourceSnapshot(s.EdgeIndex, s.SideCell, s.Channel));
			channels.Add(new TectonicInfluenceSnapshot(channel, sources, field.DistanceKm, field.SourceIndex));
		}
		return new TectonicsSnapshot(plates, crust, facts.PlateOfCell,
			new PlateBoundariesSnapshot(boundaries.PlateCount, edges, pairs,
				boundaries.CellEdgeStart, boundaries.CellEdgeIndex),
			fields, finalBoundary, channels);
	}

	static HydrologySnapshot CaptureHydrology(WorldFacts facts, TerrainSnapshot terrain)
	{
		RiverNetwork rivers = facts.Rivers;
		// 当前静态地图以地形高程为河床，不填洼。仅在编码时构造零深度列。
		var routingSnapshot = new HydrologyRoutingSnapshot(false, terrain.HeightM,
			new SnapshotArray<float>(terrain.HeightM.Count), rivers.DepressionCount, 0, 0);
		var riversSnapshot = new RiversSnapshot(rivers.Downstream, rivers.FlowAccum, rivers.FlowAccumKm2,
			rivers.IsRiver, rivers.SinkCount, rivers.RunoffAccumKm3,
			routingSnapshot, rivers.SeasonalRunoffKm3);

		RiverGraph graph = facts.RiverTopology;
		var topology = new RiverTopologySnapshot(graph.DownstreamRiver, graph.UpstreamCount, graph.NodeKind,
			graph.RiverCellCount, graph.SourceCount, graph.ConfluenceCount, graph.OutletCount,
			graph.Sources, graph.Outlets, graph.MainInflow);

		RiverGeometry lines = facts.RiverLines;
		if (lines.LineCells.Count != lines.Lines.Count)
			throw new InvalidOperationException("河线与格序列数量不一致");
		var offsets = new int[lines.LineCells.Count + 1];
		for (int line = 0; line < lines.LineCells.Count; line++)
		{
			if (lines.Lines[line].Length != lines.LineCells[line].Length)
				throw new InvalidOperationException($"第 {line} 条河线的顶点数与格数不一致");
			offsets[line + 1] = checked(offsets[line] + lines.LineCells[line].Length);
		}
		var cells = new SnapshotArray<int>(offsets[^1], destination =>
		{
			for (int line = 0; line < lines.LineCells.Count; line++)
				lines.LineCells[line].AsSpan().CopyTo(destination[offsets[line]..]);
		});
		var points = new SnapshotArray<float>(checked(offsets[^1] * 3), destination =>
		{
			int index = 0;
			foreach (var line in lines.Lines)
			foreach (var point in line)
			{
				destination[index++] = point.X;
				destination[index++] = point.Y;
				destination[index++] = point.Z;
			}
		});
		var riverLines = new RiverLinesSnapshot(lines.SourceRes, offsets, cells, points, lines.LineOutlet);

		BasinGraph basins = facts.Basins;
		var basinSnapshot = new BasinsSnapshot(basins.BasinId, basins.TerminalCell, basins.TerminatesAtOcean,
			basins.BasinCount, basins.Kind, basins.Outlet, basins.Area, basins.AreaKm2,
			basins.OceanBasinCount, basins.EndorheicBasinCount);

		LakeState lakes = facts.Lakes;
		var lakeSnapshot = new LakesSnapshot(lakes.LakeCount, lakes.BasinIdOf,
			lakes.LakeOfBasin, lakes.SurfaceElevationM, lakes.AreaKm2, lakes.VolumeKm3,
			lakes.SpillElevationM, lakes.OutletCell);

		WaterTopology water = facts.WaterSystem;
		var waterSnapshot = new WaterSystemSnapshot(water.NodeCount, water.KindOf, water.RefOf, water.Next,
			water.ViaCell, water.NodeOfRiverCell, water.NodeOfLake, water.OceanNode,
			water.RiverCount, water.LakeNodeCount, water.SinkCount);

		return new HydrologySnapshot(riversSnapshot, topology, riverLines, basinSnapshot, lakeSnapshot, waterSnapshot);
	}

	static FinalBoundarySnapshot CaptureStaticBoundaries(WorldFacts facts)
	{
		var edges = facts.PlateBoundaries.Edges;
		var sideA = new CrustType[edges.Length];
		var sideB = new CrustType[edges.Length];
		var convergence = new ConvergenceKind[edges.Length];
		for (int i = 0; i < edges.Length; i++)
		{
			sideA[i] = facts.Crust.Type[edges[i].CellA];
			sideB[i] = facts.Crust.Type[edges[i].CellB];
			convergence[i] = FinalBoundarySnapshot.StaticConvergence(facts.BoundaryFields.EdgeKind[i], sideA[i], sideB[i]);
		}
		// 静态地图没有真实速率，两列使用同一份不可变空值掩码。
		var missing = new NullableFloat64Snapshot(new SnapshotArray<byte>(edges.Length), new SnapshotArray<double>(edges.Length));
		return new FinalBoundarySnapshot(sideA, sideB, convergence, missing, missing);
	}
}
