using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace World.Data.Maps;

/// <summary>
/// 写出 <c>.wmap</c> 地图包：先算完整块目录并以新清单复核结构，再写临时文件、成功后原子替换。
/// </summary>
internal static class MapPackageWriter
{
	internal static void Write(GeographySnapshot snapshot, string destinationPath)
	{
		if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
		if (string.IsNullOrWhiteSpace(destinationPath))
			throw MapPackageFormat.Failure(MapIssueCode.InvalidValue, "package.path", "A destination path is required.");
		if (File.Exists(destinationPath))
			throw MapPackageFormat.Failure(MapIssueCode.InvalidValue, "package.path", "The destination already exists.");

		var blocks = new BlockSet();
		AddAll(snapshot, blocks);
		var manifest = snapshot.CreatePackageManifest(blocks.Descriptors);
		byte[] json = JsonSerializer.SerializeToUtf8Bytes(manifest, MapPackageFormat.JsonOptions);
		if (json.Length > GeographyManifest.MaxManifestBytes)
			throw MapPackageFormat.Failure(MapIssueCode.SizeLimit, MapPackageFormat.ManifestEntry, "The manifest is too large.");

		string directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
		if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
		string temp = destinationPath + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
			{
				MapPackageFormat.WriteEntry(archive, MapPackageFormat.ManifestEntry, json);
				foreach (var entry in blocks.Entries)
					MapPackageFormat.WriteEntry(archive, entry.Path, entry.Data());
			}
			if (File.Exists(destinationPath))
				throw MapPackageFormat.Failure(MapIssueCode.InvalidValue, "package.path", "The destination appeared while writing.");
			File.Move(temp, destinationPath);
		}
		catch
		{
			if (File.Exists(temp)) File.Delete(temp);
			throw;
		}
	}

	static void AddAll(GeographySnapshot snapshot, BlockSet blocks)
	{
		blocks.Add("grid/cell_ids", snapshot.Grid.CellIds);
		blocks.Add("terrain/final_land", snapshot.Terrain.FinalLand);
		blocks.Add("terrain/final_land_fraction", snapshot.Terrain.FinalLandFraction);
		blocks.Add("terrain/final_landmass_id", snapshot.Terrain.FinalLandmassId);
		blocks.AddValue("terrain/final_landmass_count", snapshot.Terrain.FinalLandmassCount);
		blocks.Add("terrain/final_dist_to_coast", snapshot.Terrain.FinalDistToCoast);
		blocks.Add("terrain/final_dist_to_land", snapshot.Terrain.FinalDistToLand);

		blocks.Add("surface/surface_crust_type", snapshot.Surface.SurfaceCrustType.Select(MapGeologyWire.ToCrustType).ToArray());
		blocks.Add("surface/motion_omega", Flat(snapshot.Surface.MotionOmega), 3);
		AddTectonics(blocks, snapshot.Tectonics);
		AddEnvironment(blocks, snapshot.Environment);
		AddHydrology(blocks, snapshot.Hydrology);

		var query = snapshot.QueryIndex;
		blocks.Add("query_index/nearest_landmass_id", query.NearestLandmassId);
		blocks.Add("query_index/nearest_landmass_dist_hops", query.NearestLandmassDistHops);
		blocks.Add("query_index/nearest_river_cell", query.NearestRiverCell);
		blocks.Add("query_index/nearest_river_dist_hops", query.NearestRiverDistHops);
	}

	static void AddTectonics(BlockSet blocks, TectonicsSnapshot tectonics)
	{
		blocks.Add("tectonics/plates/plate_id", tectonics.Plates.Select(v => v.PlateId).ToArray());
		blocks.Add("tectonics/plates/seed_theta", tectonics.Plates.Select(v => v.SeedTheta).ToArray());
		blocks.Add("tectonics/plates/seed_phi", tectonics.Plates.Select(v => v.SeedPhi).ToArray());
		blocks.Add("tectonics/plates/density", tectonics.Plates.Select(v => v.Density).ToArray());
		blocks.Add("tectonics/plates/omega", Flat(tectonics.Plates.Select(v => v.Omega).ToArray()), 3);
		blocks.Add("tectonics/crust/type", tectonics.Crust.Type.Select(MapGeologyWire.ToCrustType).ToArray());
		blocks.Add("tectonics/crust/province_id", tectonics.Crust.ProvinceId);
		blocks.Add("tectonics/crust/provinces/id", tectonics.Crust.Provinces.Select(v => v.Id).ToArray());
		blocks.Add("tectonics/crust/provinces/type", tectonics.Crust.Provinces.Select(v => MapGeologyWire.ToCrustType(v.Type)).ToArray());
		blocks.Add("tectonics/crust/provinces/seed_cell", tectonics.Crust.Provinces.Select(v => v.SeedCell).ToArray());
		blocks.Add("tectonics/crust/provinces/seed_plate_id", tectonics.Crust.Provinces.Select(v => v.SeedPlateId).ToArray());
		blocks.Add("tectonics/crust/provinces/cell_count", tectonics.Crust.Provinces.Select(v => v.CellCount).ToArray());
		blocks.Add("tectonics/plate_of_cell", tectonics.PlateOfCell);

		var boundaries = tectonics.PlateBoundaries;
		blocks.AddValue("tectonics/plate_boundaries/plate_count", boundaries.PlateCount);
		blocks.Add("tectonics/plate_boundaries/edges/cell_a", boundaries.Edges.Select(v => v.CellA).ToArray());
		blocks.Add("tectonics/plate_boundaries/edges/cell_b", boundaries.Edges.Select(v => v.CellB).ToArray());
		blocks.Add("tectonics/plate_boundaries/edges/plate_a", boundaries.Edges.Select(v => v.PlateA).ToArray());
		blocks.Add("tectonics/plate_boundaries/edges/plate_b", boundaries.Edges.Select(v => v.PlateB).ToArray());
		blocks.Add("tectonics/plate_boundaries/pairs/plate_a", boundaries.Pairs.Select(v => v.PlateA).ToArray());
		blocks.Add("tectonics/plate_boundaries/pairs/plate_b", boundaries.Pairs.Select(v => v.PlateB).ToArray());
		blocks.Add("tectonics/plate_boundaries/pairs/edge_start", boundaries.Pairs.Select(v => v.EdgeStart).ToArray());
		blocks.Add("tectonics/plate_boundaries/pairs/edge_count", boundaries.Pairs.Select(v => v.EdgeCount).ToArray());
		blocks.Add("tectonics/plate_boundaries/cell_edge_start", boundaries.CellEdgeStart);
		blocks.Add("tectonics/plate_boundaries/cell_edge_index", boundaries.CellEdgeIndex);

		var fields = tectonics.BoundaryFields;
		blocks.Add("tectonics/boundary_fields/edge_motion", fields.EdgeMotion);
		blocks.Add("tectonics/boundary_fields/edge_kind", fields.EdgeKind.Select(MapGeologyWire.ToBoundaryKind).ToArray());
		blocks.Add("tectonics/boundary_fields/edge_role_a", fields.EdgeRoleA.Select(MapGeologyWire.ToBoundarySideRole).ToArray());
		blocks.Add("tectonics/boundary_fields/edge_role_b", fields.EdgeRoleB.Select(MapGeologyWire.ToBoundarySideRole).ToArray());

		var final = tectonics.FinalBoundary;
		blocks.Add("tectonics/final_boundary/side_type_a", final.SideTypeA.Select(MapGeologyWire.ToCrustType).ToArray());
		blocks.Add("tectonics/final_boundary/side_type_b", final.SideTypeB.Select(MapGeologyWire.ToCrustType).ToArray());
		blocks.Add("tectonics/final_boundary/convergence_kind", final.ConvergenceKind.Select(MapGeologyWire.ToConvergenceKind).ToArray());
		blocks.AddNullable("tectonics/final_boundary/normal_km_per_ma", final.NormalKmPerMa);
		blocks.AddNullable("tectonics/final_boundary/shear_km_per_ma", final.ShearKmPerMa);

		foreach (var influence in tectonics.Channels)
		{
			string prefix = MapPackageFormat.ChannelPrefix(MapGeologyWire.ToTectonicChannel(influence.Channel));
			blocks.Add(prefix + "sources/edge_index", influence.Sources.Select(v => v.EdgeIndex).ToArray());
			blocks.Add(prefix + "sources/side_cell", influence.Sources.Select(v => v.SideCell).ToArray());
			blocks.Add(prefix + "sources/channel", influence.Sources.Select(v => MapGeologyWire.ToTectonicChannel(v.Channel)).ToArray());
			blocks.Add(prefix + "distance_km", influence.DistanceKm);
			blocks.Add(prefix + "source_index", influence.SourceIndex);
		}
	}

	static void AddEnvironment(BlockSet blocks, EnvironmentSnapshot environment)
	{
		blocks.Add("environment/cells", environment.Encode(), EnvironmentSnapshot.Columns);
		blocks.Add("environment/circulation", new[] { environment.Circulation.Spin, environment.Circulation.Tilt });
	}

	static void AddHydrology(BlockSet blocks, HydrologySnapshot hydrology)
	{
		var rivers = hydrology.Rivers;
		blocks.Add("hydrology/rivers/seasonal_runoff_km3", rivers.SeasonalRunoffKm3);
		blocks.Add("hydrology/rivers/downstream", rivers.Downstream);
		blocks.Add("hydrology/rivers/flow_accum", rivers.FlowAccum);
		blocks.Add("hydrology/rivers/flow_accum_km2", rivers.FlowAccumKm2);
		blocks.Add("hydrology/rivers/is_river", rivers.IsRiver);
		blocks.AddValue("hydrology/rivers/sink_count", rivers.SinkCount);
		blocks.Add("hydrology/rivers/runoff_accum_km3", rivers.RunoffAccumKm3);
		blocks.AddValue("hydrology/rivers/routing/used_fill", rivers.Routing.UsedFill ? (byte)1 : (byte)0);
		blocks.Add("hydrology/rivers/routing/routing_height_m", rivers.Routing.RoutingHeightM);
		blocks.Add("hydrology/rivers/routing/fill_depth_m", rivers.Routing.FillDepthM);
		blocks.AddValue("hydrology/rivers/routing/depression_count", rivers.Routing.DepressionCount);
		blocks.AddValue("hydrology/rivers/routing/filled_cell_count", rivers.Routing.FilledCellCount);
		blocks.AddValue("hydrology/rivers/routing/max_fill_depth_m", rivers.Routing.MaxFillDepthM);

		AddRiverTopology(blocks, hydrology.RiverTopology);
		blocks.AddValue("hydrology/river_lines/source_res", hydrology.RiverLines.SourceRes);
		blocks.Add("hydrology/river_lines/line_cells/point_offsets", hydrology.RiverLines.PointOffsets);
		blocks.Add("hydrology/river_lines/line_cells/cells", hydrology.RiverLines.Cells);
		blocks.Add("hydrology/river_lines/lines/points", hydrology.RiverLines.Points, 3);
		blocks.Add("hydrology/river_lines/line_outlet", hydrology.RiverLines.LineOutlet);

		AddBasins(blocks, hydrology.Basins);
		AddLakes(blocks, hydrology.Lakes);
		AddWaterSystem(blocks, hydrology.WaterSystem);
	}

	static void AddRiverTopology(BlockSet blocks, RiverTopologySnapshot graph)
	{
		blocks.Add("hydrology/river_topology/main_inflow", graph.MainInflow);
		blocks.Add("hydrology/river_topology/downstream_river", graph.DownstreamRiver);
		blocks.Add("hydrology/river_topology/upstream_count", graph.UpstreamCount);
		blocks.Add("hydrology/river_topology/node_kind", graph.NodeKind);

		blocks.AddValue("hydrology/river_topology/river_cell_count", graph.RiverCellCount);
		blocks.AddValue("hydrology/river_topology/source_count", graph.SourceCount);
		blocks.AddValue("hydrology/river_topology/confluence_count", graph.ConfluenceCount);
		blocks.AddValue("hydrology/river_topology/outlet_count", graph.OutletCount);
		blocks.Add("hydrology/river_topology/sources", graph.Sources);
		blocks.Add("hydrology/river_topology/outlets", graph.Outlets);
	}

	static void AddBasins(BlockSet blocks, BasinsSnapshot basins)
	{
		blocks.Add("hydrology/basins/basin_id", basins.BasinId);
		blocks.Add("hydrology/basins/terminal_cell", basins.TerminalCell);
		blocks.Add("hydrology/basins/terminates_at_ocean", basins.TerminatesAtOcean);
		blocks.AddValue("hydrology/basins/basin_count", basins.BasinCount);
		blocks.Add("hydrology/basins/kind", basins.Kind);
		blocks.Add("hydrology/basins/outlet", basins.Outlet);
		blocks.Add("hydrology/basins/area", basins.Area);
		blocks.Add("hydrology/basins/area_km2", basins.AreaKm2);

		blocks.AddValue("hydrology/basins/ocean_basin_count", basins.OceanBasinCount);
		blocks.AddValue("hydrology/basins/endorheic_basin_count", basins.EndorheicBasinCount);
	}

	static void AddLakes(BlockSet blocks, LakesSnapshot lakes)
	{
		blocks.AddValue("hydrology/lakes/lake_count", lakes.LakeCount);

		blocks.Add("hydrology/lakes/basin_id_of", lakes.BasinIdOf);
		blocks.Add("hydrology/lakes/lake_of_basin", lakes.LakeOfBasin);
		blocks.Add("hydrology/lakes/surface_elevation_m", lakes.SurfaceElevationM);
		blocks.Add("hydrology/lakes/area_km2", lakes.AreaKm2);
		blocks.Add("hydrology/lakes/volume_km3", lakes.VolumeKm3);
		blocks.Add("hydrology/lakes/spill_elevation_m", lakes.SpillElevationM);
		blocks.Add("hydrology/lakes/outlet_cell", lakes.OutletCell);
	}

	static void AddWaterSystem(BlockSet blocks, WaterSystemSnapshot water)
	{
		blocks.AddValue("hydrology/water_system/node_count", water.NodeCount);
		blocks.Add("hydrology/water_system/kind_of", water.KindOf);
		blocks.Add("hydrology/water_system/ref_of", water.RefOf);
		blocks.Add("hydrology/water_system/next", water.Next);
		blocks.Add("hydrology/water_system/via_cell", water.ViaCell);
		blocks.Add("hydrology/water_system/node_of_river_cell", water.NodeOfRiverCell);
		blocks.Add("hydrology/water_system/node_of_lake", water.NodeOfLake);
		blocks.AddValue("hydrology/water_system/ocean_node", water.OceanNode);
		blocks.AddValue("hydrology/water_system/river_count", water.RiverCount);
		blocks.AddValue("hydrology/water_system/lake_node_count", water.LakeNodeCount);
		blocks.AddValue("hydrology/water_system/sink_count", water.SinkCount);
	}

	static float[] Flat(IReadOnlyList<Float3Snapshot> values)
	{
		var flat = new float[values.Count * 3];
		for (int i = 0; i < values.Count; i++)
		{
			flat[i * 3] = values[i].X;
			flat[i * 3 + 1] = values[i].Y;
			flat[i * 3 + 2] = values[i].Z;
		}
		return flat;
	}

	sealed class BlockSet
	{
		public List<MapBlockDescriptor> Descriptors { get; } = new();
		public delegate ReadOnlySpan<byte> BlockData();
		public List<(string Path, BlockData Data)> Entries { get; } = new();

		// 在校验和写入时分别借用同一列，避免为每个已冻结的块再保留一份字节数组。
		public void Add<T>(string id, SnapshotArray<T> column, int columns = 0) where T : unmanaged
			=> AddRaw<T>(id, column.Count, columns, () => MemoryMarshal.AsBytes(column.AsSpan()));

		public void Add<T>(string id, T[] values, int columns = 0) where T : unmanaged
			=> AddRaw<T>(id, values.Length, columns, () => MemoryMarshal.AsBytes(values.AsSpan()));

		public void AddValue<T>(string id, T value) where T : unmanaged => Add(id, new[] { value });

		public void Add(string id, SnapshotArray<bool> values)
			=> Add(id, values.Select(value => value ? (byte)1 : (byte)0).ToArray());

		public void AddNullable(string id, NullableFloat64Snapshot column)
		{
			Add(id + "_valid", column.Validity);
			Add(id, column.Values);
		}

		void AddRaw<T>(string id, int length, int columns, BlockData read) where T : unmanaged
		{
			var type = Type.GetTypeCode(typeof(T)) switch
			{
				TypeCode.Byte => MapBlockElementType.U8,
				TypeCode.Int32 => MapBlockElementType.I32,
				TypeCode.Int64 => MapBlockElementType.I64,
				TypeCode.UInt64 => MapBlockElementType.U64,
				TypeCode.Single => MapBlockElementType.F32,
				TypeCode.Double => MapBlockElementType.F64,
				_ => throw new NotSupportedException($"Unsupported element type for {id}: {typeof(T)}"),
			};
			int[] shape = columns == 0 ? new[] { length } : new[] { length / columns, columns };
			var data = read();
			string path = "data/" + id + ".bin";
			Descriptors.Add(new MapBlockDescriptor(id, path, type, shape, data.Length, MapPackageFormat.Sha256(data)));
			Entries.Add((path, read));
		}
	}
}
