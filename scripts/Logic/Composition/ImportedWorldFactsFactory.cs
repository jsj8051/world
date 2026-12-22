using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.Data.Maps;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 从已校验的存档恢复表层和各阶段结果，还原分级地貌与柯本气候区。
/// 保留原始格序，不重跑地形、气候或汇流。
/// </summary>
internal static class ImportedWorldFactsFactory
{
	internal static ImportedWorldFactsSource Build(GeographySnapshot snapshot, CancellationToken cancellation = default,
		AlgorithmChoice viewingRule = null)
	{
		if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
		var bindCirculation = ClimateAlgorithms.BindCirculation(viewingRule ?? ClimateAlgorithms.DefaultViewingRule);
		var manifest = snapshot.Manifest;
		var ball = new Ball(manifest.H3Resolution, manifest.RenderRadius, snapshot.Grid.CellIds.AsSpan(), cancellation);
		int n = manifest.CellCount;
		if (ball.CellIds.Length != n || !ball.CellIds.AsSpan().SequenceEqual(snapshot.Grid.CellIds.AsSpan()))
			throw new InvalidOperationException("导入地图与世界网格不一致");

		cancellation.ThrowIfCancellationRequested();
		var plate = BuildPlate(snapshot, ball);
		var query = snapshot.QueryIndex;
		var surface = snapshot.Terrain;
		var terrain = new TerrainFacts(ball, manifest.SeaLevelM)
		{
			HeightM = surface.HeightM.Column,
			FinalLand = surface.FinalLand.Column,
			FinalLandFraction = surface.FinalLandFraction.Column,
			FinalLandmassId = surface.FinalLandmassId.Column,
			FinalLandmassCount = surface.FinalLandmassCount,
			FinalDistToCoast = surface.FinalDistToCoast.Column,
			FinalDistToLand = surface.FinalDistToLand.Column,
			NearestLandmassId = query.NearestLandmassId.Column,
		};
		var tectonic = BuildTectonic(snapshot.Tectonics, plate.Boundaries);
		cancellation.ThrowIfCancellationRequested();
		var (classified, climate, koppen) = RestoreEnvironment(terrain, snapshot.Environment);
		var hydrology = BuildHydrology(snapshot.Hydrology, climate);
		var index = new FinalSpatialIndex(terrain, hydrology.Rivers.IsRiver,
			query.NearestRiverCell.Column, query.NearestRiverDistHops.Column);
		cancellation.ThrowIfCancellationRequested();
		var ground = new SurfaceMap(terrain, hydrology.Lakes, manifest.SeaLevelM);
		var biomes = new BiomeFacts(ground, climate, koppen);
		var environment = new EnvironmentView(classified, climate, biomes);
		var circulation = bindCirculation(new ClimateGeography(classified), climate);
		var queries = FinalQueries.Prepare(ground, hydrology, index, cancellation);
		var facts = new WorldFacts(ball, plate, tectonic, environment, queries, circulation, EnvironmentRules.Viewing);
		cancellation.ThrowIfCancellationRequested();
		return new ImportedWorldFactsSource(snapshot, facts);
	}

	// 保存值是权威结果。分列后按原格序查询，不能使用当前的分区规则重新分类已保存的地图。
	static (ClassifiedTerrain Terrain, ClimateFacts Climate, BiomeType?[] Koppen) RestoreEnvironment(
		TerrainFacts geometry, EnvironmentSnapshot environment)
	{
		var cells = environment.Cells.AsSpan();
		var regions = new TerrainRegion[cells.Length];
		var grades = new CellClimate[cells.Length];
		var koppen = new BiomeType?[cells.Length];
		for (int i = 0; i < cells.Length; i++)
		{
			var cell = cells[i];
			regions[i] = new TerrainRegion(cell.Terrain, cell.Elevation);
			grades[i] = new CellClimate(cell.Temperature, cell.Rainfall, cell.Seasons, cell.WetSeason);
			koppen[i] = cell.Koppen;
		}
		var terrain = new ClassifiedTerrain(geometry, regions, TerrainOrigin.Imported);
		var climate = ClimateFacts.Restore(terrain, grades, environment.Circulation);
		return (terrain, climate, koppen);
	}

	static PlateFacts BuildPlate(GeographySnapshot snapshot, Ball ball)
	{
		TectonicsSnapshot tectonics = snapshot.Tectonics;
		Plate[] plates = tectonics.Plates.Select(p => new Plate
		{
			PlateId = p.PlateId,
			SeedTheta = p.SeedTheta,
			SeedPhi = p.SeedPhi,
			Omega = new Vector3(p.Omega.X, p.Omega.Y, p.Omega.Z),
			Density = p.Density,
		}).ToArray();
		CrustProvince[] provinces = tectonics.Crust.Provinces.Select(p =>
			new CrustProvince(p.Id, p.Type, p.SeedCell, p.SeedPlateId, p.CellCount)).ToArray();
		var crust = new CrustField(tectonics.Crust.Type.Column, tectonics.Crust.ProvinceId.Column, ReadOnlyColumn.Own(provinces));

		var boundariesSnapshot = tectonics.PlateBoundaries;
		PlateBoundaryEdge[] edges = boundariesSnapshot.Edges.Select(e =>
			new PlateBoundaryEdge(e.CellA, e.CellB, e.PlateA, e.PlateB)).ToArray();
		PlateBoundaryPair[] pairs = boundariesSnapshot.Pairs.Select(p =>
			new PlateBoundaryPair(p.PlateA, p.PlateB, p.EdgeStart, p.EdgeCount)).ToArray();
		var boundaries = new PlateBoundarySet(boundariesSnapshot.PlateCount, edges, pairs,
			boundariesSnapshot.CellEdgeStart.ToArray(), boundariesSnapshot.CellEdgeIndex.ToArray());
		var fieldsSnapshot = tectonics.BoundaryFields;
		var fields = new PlateBoundaryFields(fieldsSnapshot.EdgeMotion.ToArray(),
			fieldsSnapshot.EdgeKind.ToArray(), fieldsSnapshot.EdgeRoleA.ToArray(), fieldsSnapshot.EdgeRoleB.ToArray());

		return new PlateFacts(ball, tectonics.PlateOfCell.Column, ReadOnlyColumn.Own(plates),
			crust, boundaries, fields);
	}

	static TectonicInfluenceSet BuildTectonic(TectonicsSnapshot tectonics, PlateBoundarySet boundaries)
	{
		var fields = new TectonicInfluenceField[tectonics.Channels.Count];
		foreach (TectonicInfluenceSnapshot channel in tectonics.Channels)
		{
			int index = (int)channel.Channel;
			TectonicSource[] sources = channel.Sources.Select(s =>
				new TectonicSource(s.EdgeIndex, s.SideCell, s.Channel)).ToArray();
			fields[index] = new TectonicInfluenceField(channel.Channel, ReadOnlyColumn.Own(sources),
				channel.DistanceKm.Column, channel.SourceIndex.Column);
		}
		return new TectonicInfluenceSet(fields, boundaries);
	}

	// 快照已校验列长、计数和引用。按原格序和节点号交付只读列。
	static HydrologyFacts BuildHydrology(HydrologySnapshot snapshot, ClimateFacts climate)
	{
		var rivers = snapshot.Rivers;
		var network = new RiverNetwork(RunoffSource.Restore(climate))
		{
			Downstream = rivers.Downstream.Column,
			FlowAccum = rivers.FlowAccum.Column,
			FlowAccumKm2 = rivers.FlowAccumKm2.Column,
			IsRiver = rivers.IsRiver.Column,
			SinkCount = rivers.SinkCount,
			RunoffAccumKm3 = rivers.RunoffAccumKm3.Column,
			DepressionCount = rivers.Routing.DepressionCount,
			SeasonalRunoffKm3 = rivers.SeasonalRunoffKm3.Column,
		};

		var graph = snapshot.RiverTopology;
		var topology = new RiverGraph
		{
			DownstreamRiver = graph.DownstreamRiver.Column,
			MainInflow = graph.MainInflow.Column,
			UpstreamCount = graph.UpstreamCount.Column,
			NodeKind = graph.NodeKind.Column,
			RiverCellCount = graph.RiverCellCount,
			ConfluenceCount = graph.ConfluenceCount,
			Sources = graph.Sources.Column,
			Outlets = graph.Outlets.Column,
		};

		var drainage = snapshot.Basins;
		var basins = new BasinGraph
		{
			BasinId = drainage.BasinId.Column,
			TerminalCell = drainage.TerminalCell.Column,
			TerminatesAtOcean = drainage.TerminatesAtOcean.Column,
			Kind = drainage.Kind.Column,
			Outlet = drainage.Outlet.Column,
			Area = drainage.Area.Column,
			AreaKm2 = drainage.AreaKm2.Column,
			OceanBasinCount = drainage.OceanBasinCount,
		};

		var levels = snapshot.Lakes;
		var lakes = new LakeState
		{
			DepressionIdOf = basins.BasinId,
			BasinIdOf = levels.BasinIdOf.Column,
			LakeOfBasin = levels.LakeOfBasin.Column,
			SurfaceElevationM = levels.SurfaceElevationM.Column,
			AreaKm2 = levels.AreaKm2.Column,
			VolumeKm3 = levels.VolumeKm3.Column,
			SpillElevationM = levels.SpillElevationM.Column,
			OutletCell = levels.OutletCell.Column,
		};

		var nodes = snapshot.WaterSystem;
		var water = new WaterTopology
		{
			KindOf = nodes.KindOf.Column,
			RefOf = nodes.RefOf.Column,
			Next = nodes.Next.Column,
			ViaCell = nodes.ViaCell.Column,
			NodeOfRiverCell = nodes.NodeOfRiverCell.Column,
			NodeOfLake = nodes.NodeOfLake.Column,
			OceanNode = nodes.OceanNode,
			RiverCount = nodes.RiverCount,
			LakeNodeCount = nodes.LakeNodeCount,
			SinkCount = nodes.SinkCount,
		};
		return new HydrologyFacts(network, topology, BuildRiverLines(snapshot.RiverLines), basins, lakes, water);
	}

	static RiverGeometry BuildRiverLines(RiverLinesSnapshot lines)
	{
		var cells = lines.Cells.AsSpan();
		var points = lines.Points.AsSpan();
		var lineCells = new List<ReadOnlyRow<int>>(lines.LineOutlet.Count);
		var vertices = new List<ReadOnlyRow<Vector3>>(lines.LineOutlet.Count);
		for (int line = 0; line < lines.LineOutlet.Count; line++)
		{
			int start = lines.PointOffsets[line];
			int length = lines.PointOffsets[line + 1] - start;
			lineCells.Add(new ReadOnlyRow<int>(cells.Slice(start, length).ToArray()));
			vertices.Add(new ReadOnlyRow<Vector3>(ToVectors(points.Slice(start * 3, length * 3))));
		}
		return new RiverGeometry(lines.SourceRes, lineCells, vertices, [.. lines.LineOutlet]);
	}

	static Vector3[] ToVectors(ReadOnlySpan<float> flat)
	{
		var result = new Vector3[flat.Length / 3];
		for (int i = 0; i < result.Length; i++)
			result[i] = new Vector3(flat[3*i], flat[3*i+1], flat[3*i+2]);
		return result;
	}
}
