using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using World.Utils;

namespace World.Data.Maps;

/// <summary>
/// 读取 <c>.wmap</c>：严格校验清单、块目录、长度、校验和与引用关系，全部通过才返回快照。
/// 数据块按独立 zip 流并行解压/校验/解码；块间互不依赖，结果按清单序归位。
/// </summary>
internal static class MapPackageReader
{
	/// <summary>并行读取的工作线程数上限（按块数截断）。</summary>
	const int ReadWorkers = 4;

	internal static GeographySnapshot Read(string path) => Read(path, null, CancellationToken.None);

	internal static GeographySnapshot Read(string path, Action<int, int> onBlock, CancellationToken cancellation)
	{
		try
		{
			return ReadArchive(path, onBlock, cancellation);
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (MapStructureException)
		{
			throw;
		}
		catch (JsonException e)
		{
			throw MapPackageFormat.Failure(MapIssueCode.UnknownFormat, MapPackageFormat.ManifestEntry,
				"The manifest is not valid JSON: " + e.Message);
		}
		catch (InvalidDataException e)
		{
			throw MapPackageFormat.Failure(MapIssueCode.UnknownFormat, MapPackageFormat.ManifestEntry,
				"The file is not a readable ZIP package: " + e.Message);
		}
		catch (IOException e)
		{
			throw MapPackageFormat.Failure(MapIssueCode.IoFailure, "package", "Could not read the package: " + e.Message);
		}
		catch (UnauthorizedAccessException e)
		{
			throw MapPackageFormat.Failure(MapIssueCode.IoFailure, "package", "Could not open the package: " + e.Message);
		}
	}

	static GeographySnapshot ReadArchive(string path, Action<int, int> onBlock, CancellationToken cancellation)
	{
		if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
			throw MapPackageFormat.Failure(MapIssueCode.IoFailure, "package", "The map file does not exist.");
		using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
		if (stream.Length > GeographyManifest.MaxFileBytes)
			throw MapPackageFormat.Failure(MapIssueCode.SizeLimit, "package", "The map file exceeds the size limit.");
		using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
		if (archive.Entries.Count > GeographyManifest.MaxEntryCount)
			throw MapPackageFormat.Failure(MapIssueCode.SizeLimit, "package", "The package has too many entries.");

		var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
		long total = 0;
		foreach (ZipArchiveEntry entry in archive.Entries)
		{
			if (!IsSafeEntryName(entry.FullName))
				throw MapPackageFormat.Failure(MapIssueCode.UnexpectedBlock, entry.FullName, "Unsafe or unexpected entry name.");
			if (!entries.TryAdd(entry.FullName, entry))
				throw MapPackageFormat.Failure(MapIssueCode.DuplicateEntry, entry.FullName, "A ZIP entry is duplicated.");
			total = checked(total + entry.Length);
			if (total > GeographyManifest.MaxTotalUncompressedBytes)
				throw MapPackageFormat.Failure(MapIssueCode.SizeLimit, "package", "Uncompressed contents exceed the size limit.");
		}
		if (!entries.TryGetValue(MapPackageFormat.ManifestEntry, out ZipArchiveEntry manifestEntry))
			throw MapPackageFormat.Failure(MapIssueCode.MissingBlock, MapPackageFormat.ManifestEntry,
				"The package has no manifest.");

		var manifest = MapPackageFormat.ReadManifest(manifestEntry, cancellation);

		var expected = new HashSet<string>(StringComparer.Ordinal) { MapPackageFormat.ManifestEntry };
		foreach (MapBlockDescriptor block in manifest.Blocks)
		{
			if (!expected.Add(block.Path) || !entries.ContainsKey(block.Path))
				throw MapPackageFormat.Failure(MapIssueCode.MissingBlock, block.Path, "A declared data block is missing.");
		}
		foreach (string name in entries.Keys)
			if (!expected.Contains(name))
				throw MapPackageFormat.Failure(MapIssueCode.UnexpectedBlock, name, "The entry is not declared by the manifest.");

		var blocks = ReadBlocksInParallel(path, manifest, onBlock, cancellation);
		return Build(manifest, blocks);
	}

	/// <summary>各分片独占 ZIP 流，按清单序归位。出错后只继续读取序号更小的块，稳定报告首个错误。</summary>
	static DecodedMapBlock[] ReadBlocksInParallel(string path, GeographyManifest manifest,
		Action<int, int> onBlock, CancellationToken cancellation)
	{
		int count = manifest.Blocks.Count;
		var data = new DecodedMapBlock[count];
		var options = BackgroundParallelism.Options(cancellation, ReadWorkers);
		int workers = Math.Min(options.MaxDegreeOfParallelism, count);
		int completed = 0;
		var progressGate = new object();
		var errorGate = new object();
		ExceptionDispatchInfo first = null;
		int firstIndex = count;

		Parallel.For(0, workers, options, worker =>
		{
			int index = worker;
			try
			{
				using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
				using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
				for (; index < Volatile.Read(ref firstIndex); index += workers)
				{
					cancellation.ThrowIfCancellationRequested();
					MapBlockDescriptor block = manifest.Blocks[index];
					ZipArchiveEntry entry = archive.GetEntry(block.Path)
						?? throw MapPackageFormat.Failure(MapIssueCode.MissingBlock, block.Path,
							"The declared data block is missing.");
					data[index] = new DecodedMapBlock(entry, block, cancellation);
					// 计数与通知必须同序，避免取消后仍上报后续进度。
					if (onBlock != null)
						lock (progressGate)
						{
							cancellation.ThrowIfCancellationRequested();
							onBlock(++completed, count);
						}
				}
			}
			catch (Exception e) when (e is not OperationCanceledException || !cancellation.IsCancellationRequested)
			{
				lock (errorGate)
				{
					if (index >= firstIndex) return;
					Volatile.Write(ref firstIndex, index);
					first = ExceptionDispatchInfo.Capture(e);
				}
			}
		});
		cancellation.ThrowIfCancellationRequested();
		first?.Throw();
		return data;
	}

	static bool IsSafeEntryName(string name)
	{
		if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.StartsWith('/')
			|| name.Contains("..", StringComparison.Ordinal)) return false;
		return name == MapPackageFormat.ManifestEntry || (name.StartsWith("data/", StringComparison.Ordinal)
			&& name.EndsWith(".bin", StringComparison.Ordinal));
	}

	static GeographySnapshot Build(GeographyManifest manifest, DecodedMapBlock[] blocks)
	{
		var decoder = new Decoder(blocks);
		var grid = new GridSnapshot(decoder.U64("grid/cell_ids"));

		var motion = decoder.F32("surface/motion_omega");
		var surface = new SurfaceSnapshot(decoder.U8("surface/surface_crust_type").Select(MapGeologyWire.FromCrustType),
			Enumerable.Range(0, motion.Count / 3).Select(i => new Float3Snapshot(motion[i * 3], motion[i * 3 + 1], motion[i * 3 + 2])));
		var tectonics = ReadTectonics(decoder);
		var environment = EnvironmentSnapshot.Decode(decoder.U8("environment/cells"), decoder.F32("environment/circulation"), manifest.CellCount);
		var terrain = new TerrainSnapshot(decoder.F32("hydrology/rivers/routing/routing_height_m"), decoder.Bool("terrain/final_land"),
			decoder.F32("terrain/final_land_fraction"), decoder.I32("terrain/final_landmass_id"),
			decoder.I32("terrain/final_landmass_count")[0], decoder.I32("terrain/final_dist_to_coast"),
			decoder.I32("terrain/final_dist_to_land"));
		var hydrology = ReadHydrology(decoder);
		var query = new QueryIndexSnapshot(decoder.I32("query_index/nearest_landmass_id"),
			decoder.I32("query_index/nearest_landmass_dist_hops"),
			decoder.I32("query_index/nearest_river_cell"),
			decoder.I32("query_index/nearest_river_dist_hops"));

		return new GeographySnapshot(manifest, grid, terrain, surface, tectonics, environment, hydrology, query);
	}

	static TectonicsSnapshot ReadTectonics(Decoder decoder)
	{
		var plates = ReadPlates(decoder);
		var crust = ReadCrust(decoder);
		var boundaries = ReadBoundaries(decoder);
		var edgeKind = decoder.U8("tectonics/boundary_fields/edge_kind");
		var roleA = decoder.U8("tectonics/boundary_fields/edge_role_a");
		var roleB = decoder.U8("tectonics/boundary_fields/edge_role_b");
		var fields = new BoundaryFieldsSnapshot(decoder.F32("tectonics/boundary_fields/edge_motion"),
			edgeKind.Select(MapGeologyWire.FromBoundaryKind), roleA.Select(MapGeologyWire.FromBoundarySideRole),
			roleB.Select(MapGeologyWire.FromBoundarySideRole));

		var sideA = decoder.U8("tectonics/final_boundary/side_type_a");
		var sideB = decoder.U8("tectonics/final_boundary/side_type_b");
		var convergence = decoder.U8("tectonics/final_boundary/convergence_kind");
		var finalBoundary = new FinalBoundarySnapshot(sideA.Select(MapGeologyWire.FromCrustType),
			sideB.Select(MapGeologyWire.FromCrustType), convergence.Select(MapGeologyWire.FromConvergenceKind),
			decoder.Nullable("tectonics/final_boundary/normal_km_per_ma"),
			decoder.Nullable("tectonics/final_boundary/shear_km_per_ma"));
		return new TectonicsSnapshot(plates, crust, decoder.I32("tectonics/plate_of_cell"), boundaries,
			fields, finalBoundary, ReadChannels(decoder));
	}

	static PlateSnapshot[] ReadPlates(Decoder decoder)
	{
		var plateIds = decoder.I32("tectonics/plates/plate_id");
		var plates = new PlateSnapshot[plateIds.Count];
		var seedTheta = decoder.F32("tectonics/plates/seed_theta");
		var seedPhi = decoder.F32("tectonics/plates/seed_phi");
		var density = decoder.F32("tectonics/plates/density");
		var omega = decoder.F32("tectonics/plates/omega");
		for (int i = 0; i < plates.Length; i++)
			plates[i] = new PlateSnapshot(plateIds[i], seedTheta[i], seedPhi[i],
				new Float3Snapshot(omega[i * 3], omega[i * 3 + 1], omega[i * 3 + 2]), density[i]);
		return plates;
	}

	static CrustSnapshot ReadCrust(Decoder decoder)
	{
		var crustType = decoder.U8("tectonics/crust/type");
		var provinceType = decoder.U8("tectonics/crust/provinces/type");
		var provinceIds = decoder.I32("tectonics/crust/provinces/id");
		var provinces = new CrustProvinceSnapshot[provinceIds.Count];
		var seedCells = decoder.I32("tectonics/crust/provinces/seed_cell");
		var seedPlates = decoder.I32("tectonics/crust/provinces/seed_plate_id");
		var provinceCounts = decoder.I32("tectonics/crust/provinces/cell_count");
		for (int i = 0; i < provinces.Length; i++)
			provinces[i] = new CrustProvinceSnapshot(provinceIds[i], MapGeologyWire.FromCrustType(provinceType[i]),
				seedCells[i], seedPlates[i], provinceCounts[i]);
		return new CrustSnapshot(crustType.Select(MapGeologyWire.FromCrustType),
			decoder.I32("tectonics/crust/province_id"), provinces);
	}

	static PlateBoundariesSnapshot ReadBoundaries(Decoder decoder)
	{
		var cellA = decoder.I32("tectonics/plate_boundaries/edges/cell_a");
		var edges = new BoundaryEdgeSnapshot[cellA.Count];
		var cellB = decoder.I32("tectonics/plate_boundaries/edges/cell_b");
		var plateA = decoder.I32("tectonics/plate_boundaries/edges/plate_a");
		var plateB = decoder.I32("tectonics/plate_boundaries/edges/plate_b");
		for (int i = 0; i < edges.Length; i++) edges[i] = new BoundaryEdgeSnapshot(cellA[i], cellB[i], plateA[i], plateB[i]);
		var pairA = decoder.I32("tectonics/plate_boundaries/pairs/plate_a");
		var pairs = new BoundaryPairSnapshot[pairA.Count];
		var pairB = decoder.I32("tectonics/plate_boundaries/pairs/plate_b");
		var pairStart = decoder.I32("tectonics/plate_boundaries/pairs/edge_start");
		var pairCount = decoder.I32("tectonics/plate_boundaries/pairs/edge_count");
		for (int i = 0; i < pairs.Length; i++)
			pairs[i] = new BoundaryPairSnapshot(pairA[i], pairB[i], pairStart[i], pairCount[i]);
		return new PlateBoundariesSnapshot(decoder.I32("tectonics/plate_boundaries/plate_count")[0],
			edges, pairs, decoder.I32("tectonics/plate_boundaries/cell_edge_start"),
			decoder.I32("tectonics/plate_boundaries/cell_edge_index"));
	}

	static List<TectonicInfluenceSnapshot> ReadChannels(Decoder decoder)
	{
		var channels = new List<TectonicInfluenceSnapshot>();
		for (int channel = 0; channel < MapPackageFormat.ChannelNames.Length; channel++)
		{
			string prefix = MapPackageFormat.ChannelPrefix(channel);
			var sourceEdges = decoder.I32(prefix + "sources/edge_index");
			var sourceCells = decoder.I32(prefix + "sources/side_cell");
			var sourceChannels = decoder.U8(prefix + "sources/channel");
			var sources = new TectonicSourceSnapshot[sourceEdges.Count];
			for (int i = 0; i < sources.Length; i++)
				sources[i] = new TectonicSourceSnapshot(sourceEdges[i], sourceCells[i],
					MapGeologyWire.FromTectonicChannel(sourceChannels[i]));
			channels.Add(new TectonicInfluenceSnapshot(MapGeologyWire.FromTectonicChannel((byte)channel), sources,
				decoder.F32(prefix + "distance_km"), decoder.I32(prefix + "source_index")));
		}
		return channels;
	}

	static HydrologySnapshot ReadHydrology(Decoder decoder)
	{
		var rivers = new RiversSnapshot(decoder.I32("hydrology/rivers/downstream"),
			decoder.I32("hydrology/rivers/flow_accum"), decoder.F64("hydrology/rivers/flow_accum_km2"),
			decoder.Bool("hydrology/rivers/is_river"), decoder.I32("hydrology/rivers/sink_count")[0],
			decoder.F64("hydrology/rivers/runoff_accum_km3"),
			new HydrologyRoutingSnapshot(decoder.Bool("hydrology/rivers/routing/used_fill")[0],
				decoder.F32("hydrology/rivers/routing/routing_height_m"),
				decoder.F32("hydrology/rivers/routing/fill_depth_m"),
				decoder.I32("hydrology/rivers/routing/depression_count")[0],
				decoder.F64("hydrology/rivers/routing/max_fill_depth_m")[0],
				decoder.I32("hydrology/rivers/routing/filled_cell_count")[0]),
			decoder.F64("hydrology/rivers/seasonal_runoff_km3"));

		var topology = new RiverTopologySnapshot(decoder.I32("hydrology/river_topology/downstream_river"),
			decoder.I32("hydrology/river_topology/upstream_count"),
			decoder.I32("hydrology/river_topology/node_kind"),
			decoder.I32("hydrology/river_topology/river_cell_count")[0],
			decoder.I32("hydrology/river_topology/source_count")[0],
			decoder.I32("hydrology/river_topology/confluence_count")[0],
			decoder.I32("hydrology/river_topology/outlet_count")[0],
			decoder.I32("hydrology/river_topology/sources"),
			decoder.I32("hydrology/river_topology/outlets"),
			decoder.I32("hydrology/river_topology/main_inflow"));

		var riverLines = new RiverLinesSnapshot(decoder.I32("hydrology/river_lines/source_res")[0],
			decoder.I32("hydrology/river_lines/line_cells/point_offsets"),
			decoder.I32("hydrology/river_lines/line_cells/cells"),
			decoder.F32("hydrology/river_lines/lines/points"),
			decoder.I32("hydrology/river_lines/line_outlet"));

		var basins = new BasinsSnapshot(decoder.I32("hydrology/basins/basin_id"),
			decoder.I32("hydrology/basins/terminal_cell"), decoder.Bool("hydrology/basins/terminates_at_ocean"),
			decoder.I32("hydrology/basins/basin_count")[0], decoder.I32("hydrology/basins/kind"),
			decoder.I32("hydrology/basins/outlet"), decoder.I32("hydrology/basins/area"),
			decoder.F64("hydrology/basins/area_km2"),
			decoder.I32("hydrology/basins/ocean_basin_count")[0],
			decoder.I32("hydrology/basins/endorheic_basin_count")[0]);

		var lakes = new LakesSnapshot(decoder.I32("hydrology/lakes/lake_count")[0],
			decoder.I32("hydrology/lakes/basin_id_of"),
			decoder.I32("hydrology/lakes/lake_of_basin"), decoder.F32("hydrology/lakes/surface_elevation_m"),
			decoder.F64("hydrology/lakes/area_km2"), decoder.F64("hydrology/lakes/volume_km3"),
			decoder.F32("hydrology/lakes/spill_elevation_m"), decoder.I32("hydrology/lakes/outlet_cell"));

		var water = new WaterSystemSnapshot(decoder.I32("hydrology/water_system/node_count")[0],
			decoder.I32("hydrology/water_system/kind_of"), decoder.I32("hydrology/water_system/ref_of"),
			decoder.I32("hydrology/water_system/next"), decoder.I32("hydrology/water_system/via_cell"),
			decoder.I32("hydrology/water_system/node_of_river_cell"),
			decoder.I32("hydrology/water_system/node_of_lake"),
			decoder.I32("hydrology/water_system/ocean_node")[0],
			decoder.I32("hydrology/water_system/river_count")[0],
			decoder.I32("hydrology/water_system/lake_node_count")[0],
			decoder.I32("hydrology/water_system/sink_count")[0]);

		return new HydrologySnapshot(rivers, topology, riverLines, basins, lakes, water);
	}

	sealed class Decoder
	{
		readonly Dictionary<string, DecodedMapBlock> _blocks;

		public Decoder(DecodedMapBlock[] blocks)
			=> _blocks = blocks.ToDictionary(block => block.Descriptor.Id, StringComparer.Ordinal);

		public SnapshotArray<byte> U8(string id) => _blocks[id].Column<byte>();
		public SnapshotArray<int> I32(string id) => _blocks[id].Column<int>();
		public SnapshotArray<float> F32(string id) => _blocks[id].Column<float>();
		public SnapshotArray<double> F64(string id) => _blocks[id].Column<double>();
		public SnapshotArray<ulong> U64(string id) => _blocks[id].Column<ulong>();
		public SnapshotArray<bool> Bool(string id)
		{
			var bytes = U8(id);
			return new SnapshotArray<bool>(bytes.Count, values =>
			{
				for (int i = 0; i < values.Length; i++) values[i] = bytes[i] != 0;
			});
		}

		public NullableFloat64Snapshot Nullable(string id)
			=> new(U8(id + "_valid"), F64(id));

	}
}

/// <summary>只读文件头/清单探测：不声称完整校验，不构建世界。</summary>
internal static class MapPackageProbe
{
	internal static MapProbeResult Probe(string path)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
				return Invalid(MapIssueCode.IoFailure, "package", "The map file does not exist.");
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			if (stream.Length > GeographyManifest.MaxFileBytes)
				return Invalid(MapIssueCode.SizeLimit, "package", "The map file exceeds the size limit.");
			using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
			ZipArchiveEntry entry = archive.GetEntry(MapPackageFormat.ManifestEntry);
			if (entry == null) return Invalid(MapIssueCode.MissingBlock, MapPackageFormat.ManifestEntry,
				"The package has no manifest.");
			var manifest = MapPackageFormat.ReadManifest(entry);
			return new MapProbeResult(MapProbeStatus.HeaderReadable, manifest.MapId, manifest.Title,
				manifest.Format, manifest.SchemaVersion, null);
		}
		catch (MapStructureException e)
		{
			MapProbeStatus status = e.Issue.Code == MapIssueCode.UnsupportedVersion
				? MapProbeStatus.Unsupported : MapProbeStatus.Invalid;
			return new MapProbeResult(status, null, null, null, null, e.Issue);
		}
		catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
		{
			return Invalid(MapIssueCode.UnknownFormat, "package", "The file is not a readable map package.");
		}
	}

	static MapProbeResult Invalid(MapIssueCode code, string location, string message)
		=> new(MapProbeStatus.Invalid, null, null, null, null,
			new MapIssue(code, location, null, message));
}
