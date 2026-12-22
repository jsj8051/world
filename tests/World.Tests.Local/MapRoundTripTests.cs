using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using World.Application.Loading;
using World.Application.Storage;
using World.Data;
using World.Data.Maps;
using World.Data.Work;
using World.Infrastructure.Maps;
using World.Logic;

namespace World.Tests;

internal static class MapRoundTripTests
{
	// 移除湖泊生成前由正式任务生成的地图包，Regional、Earthlike、res1、种子 69。
	public static void SavedLakesSurviveImportAndExport()
	{
		var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "lakes-v4.wmap");
		var snapshot = MapPackageReader.Read(path);
		var facts = ImportedWorldFactsFactory.Build(snapshot).Facts;
		var system = facts.WaterSystem;
		Program.True(facts.Lakes.LakeCount == 1 && system.LakeNodeCount == 1
			&& system.Next.Contains(system.NodeOfLake[0]), "带湖地图应保留入湖河系");
		int lakeCell = facts.Basins.Outlet[facts.Lakes.BasinIdOf[0]];
		Program.True(facts.Surface[lakeCell].Kind == SurfaceKind.Lake
			&& facts.Surface[lakeCell].RelativeHeightM == facts.HeightM[lakeCell] - facts.Lakes.SurfaceElevationM[0]
			&& facts.EnvironmentByCell[lakeCell].Terrain == Landform.Lake
			&& facts.EnvironmentByCell[lakeCell].Koppen == null
			&& facts.WaterAccessByCell[lakeCell] == WaterAccess.Perennial, "湖面提供常年淡水");
		CheckPackage(facts);
	}

	public static void GeneratedWorldRoundTripsThroughSnapshot()
	{
		var sim = MapSamples.Generate(1, new WorldSpec());
		WorldFacts facts = sim.Facts;
		GeographySnapshot snapshot = Capture(facts);
		ImportedWorldFactsSource imported = ImportedWorldFactsFactory.Build(snapshot);
		Compare(facts, imported.Facts, snapshot.Manifest.CellCount);
		var exported = Capture(imported.Facts);
		var routing = exported.Hydrology.Rivers.Routing;
		Program.True(!routing.UsedFill && routing.FillDepthM.All(depth => depth == 0)
			&& routing.RoutingHeightM.SequenceEqual(facts.HeightM)
			&& routing.DepressionCount == facts.Rivers.DepressionCount, "再次导出必须保留河床和自然低点数");
		Program.True(exported.Tectonics.FinalBoundary.ConvergenceKind.SequenceEqual(snapshot.Tectonics.FinalBoundary.ConvergenceKind)
			&& exported.Surface.SurfaceCrustType.SequenceEqual(snapshot.Surface.SurfaceCrustType),
			"再次导出必须保留表层和边界列");
	}

	public static void RejectsContradictoryStaticColumns()
	{
		var map = Capture(MapSamples.Generate(1, new WorldSpec()).Facts);
		var crust = map.Surface.SurfaceCrustType.ToArray();
		crust[0] = crust[0] == CrustType.Oceanic ? CrustType.Continental : CrustType.Oceanic;
		var surface = new SurfaceSnapshot(crust, map.Surface.MotionOmega);
		Reject("surface.surfaceCrustType", () => new GeographySnapshot(map.Manifest, map.Grid, map.Terrain,
			surface, map.Tectonics, map.Environment, map.Hydrology, map.QueryIndex));

		var plates = map.Tectonics;
		var boundary = plates.FinalBoundary;
		var sides = boundary.SideTypeA.ToArray();
		sides[0] = sides[0] == CrustType.Oceanic ? CrustType.Continental : CrustType.Oceanic;
		var inconsistent = new FinalBoundarySnapshot(sides, boundary.SideTypeB, boundary.ConvergenceKind,
			boundary.NormalKmPerMa, boundary.ShearKmPerMa);
		var tectonics = new TectonicsSnapshot(plates.Plates, plates.Crust, plates.PlateOfCell, plates.PlateBoundaries,
			plates.BoundaryFields, inconsistent, plates.Channels);
		Reject("tectonics.finalBoundary", () => new GeographySnapshot(map.Manifest, map.Grid, map.Terrain,
			map.Surface, tectonics, map.Environment, map.Hydrology, map.QueryIndex));

		var routing = map.Hydrology.Rivers.Routing;
		var depth = routing.FillDepthM.ToArray();
		depth[0] = 1;
		Reject("hydrology.rivers.routing.fillDepthM", () => new HydrologyRoutingSnapshot(false,
			routing.RoutingHeightM, depth, routing.DepressionCount, 0, 0).Validate(depth.Length));

		static void Reject(string location, Action validate)
		{
			try { validate(); }
			catch (MapStructureException error)
			{
				Program.True(error.Issue.Location == location, $"错误应定位到 {location}");
				return;
			}
			throw new Exception($"未拒绝矛盾数据 {location}");
		}
	}

	public static void PackageWriteReadPreservesFacts()
	{
		var world = StaticWorldGenerator.Generate(new World.H3Grid.Ball(2, PlanetGeometry.ProductionRadius),
			new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 });
		CheckPackage(world.Facts);
		var regional = MapSamples.Generate(1, new WorldSpec { Seed = 42 });
		Program.True(regional.Facts.Rivers.SeasonalRunoffKm3.Length == regional.Facts.HeightM.Length, "生产地图发布季节分量");
		CheckPackage(regional.Facts);
	}

	public static void ImportPreservesEquidistantIndexChoices()
	{
		var facts = MapSamples.Generate(2, new WorldSpec { Layout = ContinentLayout.Earthlike, Seed = 42 }).Facts;
		var index = facts.SpatialIndex;
		var landChoices = index.NearestLandmassId.ToArray();
		var riverChoices = index.NearestRiverCell.ToArray();
		// 对两个距离均为一跳的候选，存档可合法选择与当前 BFS 顺序不同的对象。
		bool changedLandmass = false, changedRiver = false;
		for (int i = 0; i < facts.Ball.CellIds.Length && !(changedLandmass && changedRiver); i++)
		{
			foreach (int neighbor in facts.Ball.CellNeighbors[i])
			{
				if (!changedLandmass && index.NearestLandmassDistHops[i] == 1 && facts.FinalLand[neighbor]
					&& index.NearestLandmassId[i] != facts.FinalLandmassId[neighbor])
				{
					landChoices[i] = facts.FinalLandmassId[neighbor];
					changedLandmass = true;
				}
				if (!changedRiver && index.NearestRiverDistHops[i] == 1 && facts.Rivers.IsRiver[neighbor]
					&& index.NearestRiverCell[i] != neighbor)
				{
					riverChoices[i] = neighbor;
					changedRiver = true;
				}
			}
		}
		Program.True(changedLandmass && changedRiver, "样本应同时覆盖并列最近的陆块与河格");
		var original = Capture(facts);
		var chosen = new QueryIndexSnapshot(landChoices, index.NearestLandmassDistHops, riverChoices, index.NearestRiverDistHops);
		var snapshot = new GeographySnapshot(original.Manifest, original.Grid, original.Terrain, original.Surface,
			original.Tectonics, original.Environment, original.Hydrology, chosen);
		var restored = ImportedWorldFactsFactory.Build(snapshot).Facts;
		Program.True(ReferenceEquals(snapshot.QueryIndex.NearestLandmassDistHops.Column, snapshot.Terrain.FinalDistToLand.Column)
			&& ReferenceEquals(restored.FinalDistToLand, restored.SpatialIndex.NearestLandmassDistHops),
			"导入后同义距离必须共用同一列");
		Program.True(restored.SpatialIndex.NearestLandmassId.SequenceEqual(landChoices)
			&& restored.SpatialIndex.NearestRiverCell.SequenceEqual(riverChoices), "导入必须保留存档的并列选择");
		CheckPackage(restored);
	}

	static void CheckPackage(WorldFacts facts)
	{
		GeographySnapshot snapshot = Capture(facts);
		string directory = Path.Combine(Environment.CurrentDirectory, ".tmp-map-tests-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		string path = Path.Combine(directory, "roundtrip.wmap");
		try
		{
			var storage = new MapPackageFileStorage();
			var saver = new FileSaveComponent<GeographySnapshot>(storage, directory);
			var loader = new FileLoadComponent<GeographySnapshot>(storage, directory);
			Program.True(saver.Save(snapshot, "roundtrip.wmap") == "roundtrip.wmap", "Saver returned an unexpected path.");
			Program.Throws(() => saver.Save(snapshot, "roundtrip.wmap"), "Map storage must refuse overwriting a saved map.");
			MapProbeResult probe = MapPackageProbe.Probe(path);
			Program.True(probe.Status == MapProbeStatus.HeaderReadable,
				$"Probe failed: {probe.Status}/{probe.Issue?.Code}: {probe.Issue?.Message}");
			GeographySnapshot read = loader.Load("roundtrip.wmap");
			var reversed = read.Manifest.Blocks.Reverse().ToArray();
			var reordered = read.CreatePackageManifest(reversed);
			int offsetIndex = Array.FindIndex(reversed, block => block.Id == "hydrology/river_lines/line_cells/point_offsets");
			var offsets = reversed[offsetIndex];
			reversed[offsetIndex] = new MapBlockDescriptor(offsets.Id, offsets.Path, offsets.ElementType,
				new[] { offsets.Shape[0] + 1 }, offsets.ByteLength + sizeof(int), offsets.Sha256);
			reordered.ValidateLayout();
			Program.Throws(() => read.CreatePackageManifest(reversed), "河段偏移表长度必须与河线数量匹配");
			Program.True(read.Manifest.SchemaVersion == 4
				&& read.Manifest.Blocks.Any(b => b.Id == "hydrology/rivers/seasonal_runoff_km3")
				&& !read.Manifest.Blocks.Any(b => b.Id == "hydrology/rivers/monthly_discharge_m3s") && read.Manifest.Blocks.Any(b => b.Id == "environment/cells")
				&& !read.Manifest.Blocks.Any(b => b.Id.StartsWith("climate/", StringComparison.Ordinal) || b.Id == "terrain/height_m"),
				"存档只写入分级环境和水文所需的地形几何");
			var restored = ImportedWorldFactsFactory.Build(read).Facts;
			Compare(facts, restored, read.Manifest.CellCount);
			var heights = restored.HeightM.ToArray();
			var downstream = restored.Rivers.Downstream.ToArray();
			var nearest = restored.SpatialIndex.NearestRiverCell.ToArray();
			heights[0] = float.NaN;
			downstream[0] = nearest[0] = int.MinValue;
			Program.True(restored.HeightM[0] == read.Terrain.HeightM[0]
				&& restored.Rivers.Downstream[0] == read.Hydrology.Rivers.Downstream[0]
				&& restored.SpatialIndex.NearestRiverCell[0] == read.QueryIndex.NearestRiverCell[0],
				"修改显式副本不能污染已发布地图或存档快照");
			saver.Save(Capture(restored), "resaved.wmap");
			var resaved = loader.Load("resaved.wmap");
			Compare(facts, ImportedWorldFactsFactory.Build(resaved).Facts, read.Manifest.CellCount);
			var blocks = read.Manifest.Blocks.ToDictionary(b => b.Id, b => b.Sha256);
			Program.True(resaved.Manifest.Blocks.Count == blocks.Count &&
				resaved.Manifest.Blocks.All(b => blocks.TryGetValue(b.Id, out var digest) && b.Sha256 == digest),
				"再次写入时所有当前格式数据块必须保持一致");
			var bytes = read.Environment.Encode();
			bytes[0] = byte.MaxValue;
			Program.True(read.Environment.Cells[0] == facts.EnvironmentByCell[0], "存档不应共享可变缓冲区");
		}
		finally
		{
			if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
		}
	}

	public static void ParallelReadReportsBlockProgress()
	{
		var sim = MapSamples.Generate(1, new WorldSpec());
		string directory = Path.Combine(Environment.CurrentDirectory, ".tmp-map-parallel-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		string path = Path.Combine(directory, "parallel.wmap");
		try
		{
			MapPackageWriter.Write(Capture(sim.Facts), path);
			int calls = 0, last = 0, total = 0;
			GeographySnapshot read = MapPackageReader.Read(path,
				(done, all) =>
				{
					Interlocked.Increment(ref calls);
					Interlocked.Exchange(ref last, done);
					Interlocked.Exchange(ref total, all);
				}, CancellationToken.None);

			Program.True(Volatile.Read(ref calls) > 0, "并行读取没有上报进度");
			Program.True(Volatile.Read(ref last) == Volatile.Read(ref total)
				&& Volatile.Read(ref total) == read.Manifest.Blocks.Count,
				$"并行进度终值异常 calls={Volatile.Read(ref calls)} last={Volatile.Read(ref last)} " +
				$"total={Volatile.Read(ref total)} blocks={read.Manifest.Blocks.Count}");
		}
		finally
		{
			if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
		}
	}

	public static void BrowseFlowRetainsFailure()
	{
		var loader = new FileLoadComponent<GeographySnapshot>(new MapPackageFileStorage(), Environment.CurrentDirectory);
		var flow = new MapBrowseFlow(loader);
		try
		{
			Program.Throws(() => flow.Poll(), "尚未启动不能轮询");
			Program.Throws(() => flow.Start(" "), "不能加载空路径");
			flow.Start($"missing-{Guid.NewGuid():N}.wmap");
			Program.Throws(() => flow.Start("second.wmap"), "浏览任务只能启动一次");
			Program.True(SpinWait.SpinUntil(() => flow.Poll().State != LoadState.Running, 5000), "缺失文件应结束加载");
			var outcome = flow.Poll();
			Program.True(outcome.State == LoadState.Failed && outcome.Result == null && outcome.Failure != null
				&& ReferenceEquals(outcome.Failure, flow.Poll().Failure), "终态应保留首次错误，不交付部分地图");
		}
		finally { flow.Dispose(); }
		flow.Dispose();
		Program.Throws(() => flow.Poll(), "释放后不能轮询");
		Program.Throws(() => flow.Start("another.wmap"), "释放后不能启动");
	}

	public static void BrowseJobSignalsCompletionAndBuildsFacts()
	{
		var sim = MapSamples.Generate(1, new WorldSpec());
		string directory = Path.Combine(Environment.CurrentDirectory, ".tmp-map-job-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		string path = Path.Combine(directory, "job.wmap");
		try
		{
			MapPackageWriter.Write(Capture(sim.Facts), path);
			var loader = new FileLoadComponent<GeographySnapshot>(new MapPackageFileStorage(), directory);
			var job = new MapBrowseJob(loader);
			var stages = new List<string>();
			int completions = 0;
			job.Signal += signal =>
			{
				if (signal.Kind == WorkSignalKind.StageStarted) stages.Add(signal.StageId);
				if (signal.Kind == WorkSignalKind.JobCompleted) completions++;
			};
			ImportedWorldFactsSource source = job.Run("job.wmap", CancellationToken.None);

			Program.True(stages.SequenceEqual(new[] { "decode", "facts" }) && completions == 1,
				"导入应依次解码、装配并只完成一次");
			Program.True(source.Facts.Ball.CellIds.Length > 0, "浏览 Job 没有装配出世界事实");

			using var cancel = new CancellationTokenSource();
			var cancelledJob = new MapBrowseJob(loader);
			bool published = false;
			cancelledJob.Signal += signal =>
			{
				if (signal.Kind == WorkSignalKind.StageStarted && signal.StageId == MapBrowseJob.FactsStage)
					cancel.Cancel();
				published |= signal.Kind == WorkSignalKind.JobCompleted;
			};
			try
			{
				cancelledJob.Run("job.wmap", cancel.Token);
				throw new Exception("装配开始时取消仍交付了地图");
			}
			catch (OperationCanceledException error) when (error.CancellationToken == cancel.Token)
			{
				Program.True(!published, "取消装配后不应发出完成信号");
			}
		}
		finally
		{
			if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
		}
	}

	public static void CancelledReadStopsProgressAndReleasesFile()
	{
		using var cancel = new CancellationTokenSource();
		string path = Path.Combine(Environment.CurrentDirectory, $".tmp-cancel-{Guid.NewGuid():N}.wmap");
		try
		{
			MapPackageWriter.Write(Capture(MapSamples.Generate(1, new WorldSpec()).Facts), path);
			int callbacks = 0;
			try
			{
				MapPackageReader.Read(path, (_, _) =>
				{
					callbacks++;
					cancel.Cancel();
				}, cancel.Token);
				throw new Exception("取消后仍然交付了快照");
			}
			catch (OperationCanceledException e) when (e.CancellationToken == cancel.Token)
			{
				Program.True(callbacks == 1, "取消后不应上报更多数据块");
			}
			using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
		}
		finally { File.Delete(path); }
	}

	public static void CorruptBlocksReportFirstManifestError()
	{
		string path = Path.Combine(Environment.CurrentDirectory, $".tmp-corrupt-{Guid.NewGuid():N}.wmap");
		try
		{
			MapPackageWriter.Write(Capture(MapSamples.Generate(1, new WorldSpec()).Facts), path);
			const string ids = "data/grid/cell_ids.bin";
			const string mask = "data/terrain/final_land.bin";
			using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
			{
				using (var stream = zip.GetEntry(mask).Open()) stream.SetLength(0);
			}
			ExpectFailure(MapIssueCode.InvalidShape, mask);
			using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
			using (var stream = zip.GetEntry(ids).Open())
			{
				int original = stream.ReadByte();
				stream.Position = 0;
				stream.WriteByte((byte)(original ^ 1));
			}
			ExpectFailure(MapIssueCode.ChecksumMismatch, ids);

			void ExpectFailure(MapIssueCode code, string location)
			{
				try { MapPackageReader.Read(path); }
				catch (MapStructureException error)
				{
					Program.True(error.Issue.Code == code && error.Issue.Location == location,
						$"预期 {location} 的 {code}，实际为 {error.Issue.Location} 的 {error.Issue.Code}");
					return;
				}
				throw new Exception("读取了损坏的数据块");
			}
		}
		finally { File.Delete(path); }
	}

	public static void CatalogOmitsForeignSchemas()
	{
		var root = Directory.CreateTempSubdirectory("world-map-catalog-");
		try
		{
			var catalog = new GameMapCatalog(root.FullName, "maps");
			var maps = root.CreateSubdirectory("maps");
			foreach (int schema in new[] { 1, 2, 3, 5 })
			{
				using var zip = ZipFile.Open(Path.Combine(maps.FullName, $"map-{schema}.wmap"), ZipArchiveMode.Create);
				using var manifest = new StreamWriter(zip.CreateEntry("manifest.json").Open());
				manifest.Write(System.Text.Json.JsonSerializer.Serialize(new { format = "world.geography", schemaVersion = schema, otherFields = true }));
			}
			Program.True(catalog.List().Count == 0 && maps.GetFiles().Length == 4, "旧图与其他版本不显示，原文件不变");
			foreach (var file in maps.GetFiles())
			{
				var contents = File.ReadAllBytes(file.FullName);
				var probe = MapPackageProbe.Probe(file.FullName);
				Program.True(probe.Status == MapProbeStatus.Unsupported, "非当前版本必须在读取数据块之前拒绝");
				try
				{
					MapPackageReader.Read(file.FullName);
					throw new Exception("读取了非当前版本的地图");
				}
				catch (MapStructureException e)
				{
					Program.True(e.Issue.Code == MapIssueCode.UnsupportedVersion && e.Issue.Location == "manifest.schemaVersion",
						"直接读取必须报告版本错误");
				}
				Program.True(contents.SequenceEqual(File.ReadAllBytes(file.FullName)), "拒绝读取时原文件必须保持不变");
			}
			string invalid = Path.Combine(maps.FullName, "invalid.wmap");
			using (var zip = ZipFile.Open(invalid, ZipArchiveMode.Create))
			{
				using var manifest = new StreamWriter(zip.CreateEntry("manifest.json").Open());
				manifest.Write("""{"format":"world.geography","schemaVersion":4,"otherFields":true}""");
			}
			Program.True(catalog.List().Single().Probe.Status == MapProbeStatus.Invalid, "当前格式的损坏文件仍报告无效");
		}
		finally
		{
			root.Delete(recursive: true);
		}
	}

	public static void EnvironmentRejectsInvalidGradesAndWaterTypes()
	{
		var snapshot = Capture(MapSamples.Generate(1, new WorldSpec { Layout = ContinentLayout.Earthlike }).Facts);
		var env = snapshot.Environment;
		int n = snapshot.Manifest.CellCount;
		byte[] bytes = env.Encode();
		Program.True(bytes.Length == 7 * n, "每格保存七个环境字节");
		void Validate(byte[] data, float spin = 1) =>
			EnvironmentSnapshot.Decode(new(data), new(new[] { spin, 23.44f }), n)
				.Validate(snapshot.Terrain, snapshot.Hydrology.Basins, snapshot.Hydrology.Lakes, n);
		Validate(bytes);
		Program.Throws(() => Validate(bytes[..^1]), "环境列缺字节");
		Program.Throws(() => Validate(bytes, float.NaN), "非法行星参数");
		for (int column = 0; column < EnvironmentSnapshot.Columns; column++)
		{
			var invalid = (byte[])bytes.Clone();
			invalid[column] = byte.MaxValue;
			Program.Throws(() => Validate(invalid), $"第 {column} 列超出等级范围");
		}
		int sea = Enumerable.Range(0, n).First(i => env.Cells[i].Terrain == Landform.Ocean);
		int land = Enumerable.Range(0, n).First(i => env.Cells[i].Koppen.HasValue);
		bytes[EnvironmentSnapshot.Columns * sea + 6] = (byte)BiomeType.IceCap;
		Program.Throws(() => Validate(bytes), "海格不能有陆地柯本类型");
		bytes = env.Encode();
		bytes[EnvironmentSnapshot.Columns * land + 6] = 0;
		Program.Throws(() => Validate(bytes), "陆格必须有生态气候");
	}

	public static void PackageRejectsMissingAndCorruptFiles()
	{
		string directory = Path.Combine(Environment.CurrentDirectory, ".tmp-map-bad-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		try
		{
			string missing = Path.Combine(directory, "missing.wmap");
			Program.True(MapPackageProbe.Probe(missing).Status == MapProbeStatus.Invalid, "Missing file probed as valid.");
			Program.Throws(() => MapPackageReader.Read(missing), "Missing file was read.");

			string corrupt = Path.Combine(directory, "corrupt.wmap");
			File.WriteAllBytes(corrupt, new byte[] { 0x50, 0x4b, 0x03, 0x04, 0, 0, 0, 0 });
			Program.True(MapPackageProbe.Probe(corrupt).Status == MapProbeStatus.Invalid, "Truncated ZIP probed as valid.");
			Program.Throws(() => MapPackageReader.Read(corrupt), "Truncated ZIP was read.");
		}
		finally
		{
			if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
		}
	}

	static GeographySnapshot Capture(WorldFacts facts) => GeographySnapshotCapture.Capture(facts, Guid.NewGuid(),
		"roundtrip", string.Empty, DateTimeOffset.UtcNow, "tests");

	static void Compare(WorldFacts expected, WorldFacts actual, int n)
	{
		Program.True(expected.PlateOfCell.SequenceEqual(actual.PlateOfCell)
			&& expected.Crust.Type.SequenceEqual(actual.Crust.Type)
			&& expected.Crust.ProvinceId.SequenceEqual(actual.Crust.ProvinceId)
			&& expected.PlateBoundaries.Edges.SequenceEqual(actual.PlateBoundaries.Edges)
			&& expected.BoundaryFields.EdgeMotion.SequenceEqual(actual.BoundaryFields.EdgeMotion),
			"原生板块、壳型、陆壳省和边界必须完整往返");
		Program.True(expected.FinalLandFraction.SequenceEqual(actual.FinalLandFraction)
			&& expected.FinalLandmassCount == actual.FinalLandmassCount
			&& expected.FinalLandmassId.SequenceEqual(actual.FinalLandmassId)
			&& expected.FinalDistToCoast.SequenceEqual(actual.FinalDistToCoast)
			&& expected.FinalDistToLand.SequenceEqual(actual.FinalDistToLand),
			"陆占比、陆块编号和双向岸距必须完整往返");
		var saved = Capture(actual);
		Program.True(saved.Surface.SurfaceCrustType.SequenceEqual(expected.Crust.Type)
			&& saved.Surface.MotionOmega.Select(v => new Godot.Vector3(v.X, v.Y, v.Z)).SequenceEqual(expected.Plates.Select(p => p.Omega)),
			"保存的表层壳型和显示运动必须与生成值一致");
		for (int i = 0; i < expected.PlateBoundaries.Edges.Length; i++)
		{
			var edge = expected.PlateBoundaries.Edges[i];
			var a = expected.Crust.Type[edge.CellA];
			var b = expected.Crust.Type[edge.CellB];
			var kind = expected.BoundaryFields.EdgeKind[i] != BoundaryKind.Convergent ? default
				: a == CrustType.Continental && b == CrustType.Continental ? ConvergenceKind.Collision : ConvergenceKind.Subduction;
			Program.True(saved.Tectonics.FinalBoundary.SideTypeA[i] == a && saved.Tectonics.FinalBoundary.SideTypeB[i] == b
				&& saved.Tectonics.FinalBoundary.ConvergenceKind[i] == kind, "保存的边界壳型与汇聚分类不一致");
		}
		Program.True(expected.EnvironmentByCell.SequenceEqual(actual.EnvironmentByCell), "环境等级和柯本区必须完整往返");
		foreach (var kind in Enum.GetValues<World.Logic.WindKind>())
		{
			var original = expected.Wind.Get(kind);
			var restored = actual.Wind.Get(kind);
			Program.True(original.Annual.SequenceEqual(restored.Annual)
				&& original.AnnualSpeed.SequenceEqual(restored.AnnualSpeed)
				&& original.MonthCount == restored.MonthCount, $"{kind} 年均风或月份数量发生变化");
			for (int month = 0; month < original.MonthCount; month++)
				Program.True(original.VectorsAt(month + 1).SequenceEqual(restored.VectorsAt(month + 1)), $"{kind} 月风发生变化");
		}
		Program.True(expected.WaterAccessByCell.SequenceEqual(actual.WaterAccessByCell), "读档后可取用淡水应一致");
		Program.True(actual.RiverTopology.MainInflow.SequenceEqual(expected.RiverTopology.MainInflow),
			"主支选择必须完整往返");
		for (int month = 0; month <= 12; month++)
			for (int i = 0; i < n; i++)
				Program.True(expected.Rivers.DischargeM3s(i, month) == actual.Rivers.DischargeM3s(i, month),
					"年均和各月流量应完整往返");
		Program.True(actual.Ball.Res == expected.Ball.Res && actual.Ball.CellIds.Length == n, "Grid shape changed.");
		for (int i = 0; i < n; i++)
		{
			Program.True(expected.Ball.CellIds[i] == actual.Ball.CellIds[i], $"Cell order changed at {i}.");
			Program.True(BitConverter.SingleToInt32Bits(expected.HeightM[i])
				== BitConverter.SingleToInt32Bits(actual.HeightM[i]), $"Elevation changed at {i}.");
			Program.True(expected.FinalLand[i] == actual.FinalLand[i], $"Land mask changed at {i}.");
			Program.True(expected.Rivers.Downstream[i] == actual.Rivers.Downstream[i], $"Flow changed at {i}.");

		}
		Program.True(expected.Rivers.IsRiver.SequenceEqual(actual.Rivers.IsRiver)
			&& expected.RiverTopology.DownstreamRiver.SequenceEqual(actual.RiverTopology.DownstreamRiver)
			&& expected.RiverTopology.NodeKind.SequenceEqual(actual.RiverTopology.NodeKind)
			&& expected.Basins.BasinId.SequenceEqual(actual.Basins.BasinId)
			&& expected.Basins.Outlet.SequenceEqual(actual.Basins.Outlet),
			"河格、河网连接、节点类型和路由流域必须完整往返");
		Program.True(expected.RiverLines.LineOutlet.SequenceEqual(actual.RiverLines.LineOutlet)
			&& expected.RiverLines.LineCells.Count == actual.RiverLines.LineCells.Count
			&& expected.RiverLines.Lines.Count == actual.RiverLines.Lines.Count, "河线数量和出口必须完整往返");
		for (int i = 0; i < expected.RiverLines.Lines.Count; i++)
			Program.True(expected.RiverLines.LineCells[i].SequenceEqual(actual.RiverLines.LineCells[i])
				&& expected.RiverLines.Lines[i].SequenceEqual(actual.RiverLines.Lines[i]), $"第 {i} 条河线发生变化");
		Program.True(expected.Lakes.LakeCount == actual.Lakes.LakeCount, "Lake count changed.");
		Program.True(expected.Lakes.VolumeKm3.SequenceEqual(actual.Lakes.VolumeKm3)
			&& expected.Lakes.SurfaceElevationM.SequenceEqual(actual.Lakes.SurfaceElevationM)
			&& expected.Lakes.LakeOfBasin.SequenceEqual(actual.Lakes.LakeOfBasin)
			&& expected.WaterSystem.NodeOfLake.SequenceEqual(actual.WaterSystem.NodeOfLake)
			&& expected.Lakes.OutletCell.SequenceEqual(actual.Lakes.OutletCell)
			&& expected.WaterSystem.Next.SequenceEqual(actual.WaterSystem.Next), "湖泊与水系应完整往返");
		var index = expected.SpatialIndex;
		var restoredIndex = actual.SpatialIndex;
		Program.True(index.NearestLandmassId.SequenceEqual(restoredIndex.NearestLandmassId)
			&& index.NearestLandmassDistHops.SequenceEqual(restoredIndex.NearestLandmassDistHops)
			&& index.NearestRiverCell.SequenceEqual(restoredIndex.NearestRiverCell)
			&& index.NearestRiverDistHops.SequenceEqual(restoredIndex.NearestRiverDistHops),
			"最近陆块、河格及其距离必须完整往返");
	}
}
