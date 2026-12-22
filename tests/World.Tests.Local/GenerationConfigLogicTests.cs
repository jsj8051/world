using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using World.Application.Configuration;
using World.Application.Generation;
using World.Application.Storage;
using World.Data;
using World.Data.Civilization;
using World.Data.Configuration;
using World.Data.Generation;
using World.Infrastructure;
using World.Infrastructure.Generation;
using World.Utils;

namespace World.Tests;

internal static class GenerationConfigLogicTests
{
	sealed record SampleConfig : ProfileSettings
	{
		internal int Count { get; set; } = 3;

		public override void Validate()
		{
			if (Count < 0) throw new ArgumentOutOfRangeException(nameof(Count));
		}
	}

	public static void DraftUsesConfigDefaultsAndValidation()
	{
		var state = new ConfigurationDraft<SampleConfig>();
		Program.True(state.Applied.Count == 3 && !state.HasUnappliedChanges, "默认值应初始化为已应用状态。");
		var edited = state.Draft;
		edited.Count = 8;
		state.Edit(edited);
		Program.True(state.HasUnappliedChanges, "独立领域配置编辑应标记为未应用。");
		Program.Throws(() => state.GetApplied(), "未应用的独立领域配置不应被提交。");
		state.Apply();
		Program.True(state.GetApplied().Count == 8, "配置应用后应读取新值。");
		state.ResetDraft();
		Program.True(state.Draft.Count == 3 && state.Applied.Count == 8 && state.HasUnappliedChanges,
			"重置草稿不应覆盖已应用配置。");
		Program.Throws(() => state.Edit(new SampleConfig { Count = -1 }), "草稿应拒绝领域非法配置。");
	}

	public static void DefaultsStartAppliedAndEditsRequireExplicitApply()
	{
		var store = new MemoryStore();
		var session = new ConfigurationSession<GenerationConfig>(store, "profiles.json", AppContext.BaseDirectory);
		Program.True(session.Applied.Seed == 42 && !session.HasUnappliedChanges,
			"A fresh session must start with the defaults applied.");
		Program.True(session.GetApplied().Seed == 42 && store.Writes == 0,
			"Applied defaults could not start generation.");
		var edit = session.Draft; edit.Seed = 84; session.Edit(edit);
		Program.True(session.HasUnappliedChanges, "An edit did not mark the session dirty.");
		Program.Throws(() => session.GetApplied(), "Dirty generation accepted.");
		session.Save("Draft");
		Program.True(session.Applied.Seed == 42 && session.HasUnappliedChanges, "Save implicitly applied draft.");
		session.Apply();
		Program.True(session.GetApplied().Seed == 84 && store.Writes == 1, "Applied config incorrect.");
	}

	public static void ProfileNamingSelectionAndDeletionRemainSeparateFromApply()
	{
		var session = new ConfigurationSession<GenerationConfig>(new MemoryStore(), "profiles.json", AppContext.BaseDirectory);
		session.Save(" First ");
		Guid first = session.SelectedProfileId.Value;
		Program.True(session.Profiles[0].Name == "First", "Name was not normalized.");
		session.Save("Second", true);
		Guid second = session.SelectedProfileId.Value;
		Program.True(first != second && session.Profiles.Count == 2, "Save as new reused identity.");
		session.Select(first); session.Rename(first, "Renamed");
		Program.True(session.SelectedProfileId == first && session.Profiles[0].Name == "Renamed", "Rename changed selection.");
		Program.Throws(() => session.Rename(second, " renamed "), "Duplicate name accepted.");
		session.Apply(); session.Delete(first);
		Program.True(session.SelectedProfileId == null && session.Profiles.Count == 1 && session.Applied.Seed == 42,
			"Delete changed applied config or retained selection.");
		Program.Throws(() => session.Select(first), "Deleted profile selected.");
		session.ResetDraft();
		Program.True(session.Draft.Seed == 42 && session.Applied.Seed == 42, "Reset erased applied config.");
	}

	public static void StoreFailuresDoNotPartiallyCommitSession()
	{
		var store = new MemoryStore();
		var session = new ConfigurationSession<GenerationConfig>(store, "profiles.json", AppContext.BaseDirectory);
		session.Save("Original");
		Guid original = session.SelectedProfileId.Value;
		store.FailWrite = true;
		Program.Throws(() => session.Save("New", true), "Failed save succeeded.");
		Program.Throws(() => session.Rename(original, "Changed"), "Failed rename succeeded.");
		Program.Throws(() => session.Delete(original), "Failed delete succeeded.");
		Program.True(session.Profiles.Count == 1 && session.Profiles[0].Name == "Original" && session.SelectedProfileId == original,
			"Failed write partially changed catalog or selection.");
		Program.True(store.Catalog.Profiles.Count == 1 && store.Catalog.Profiles[0].Name == "Original", "Store catalog was mutated before write.");
		Program.Throws(() => session.Edit(new GenerationConfig { PlateCount = 25 }), "Invalid edit accepted.");
		Program.True(session.Draft.PlateCount == 8, "Failed edit mutated draft.");
	}

	public static void InvalidCatalogIsProtectedButTemporaryGenerationWorks()
	{
		var store = new MemoryStore { FailLoad = true };
		var session = new ConfigurationSession<GenerationConfig>(store, "profiles.json", AppContext.BaseDirectory);
		Program.True(!string.IsNullOrEmpty(session.LoadProblem), "Load failure was hidden.");
		Program.Throws(() => session.Save("Overwrite"), "Broken catalog overwritten.");
		session.Apply();
		Program.True(session.GetApplied().Seed == 42 && store.Writes == 0, "Broken catalog blocks temporary generation.");
	}

	public static void SessionClonesAllInboundAndOutboundData()
	{
		var store = new MemoryStore();
		var session = new ConfigurationSession<GenerationConfig>(store, "profiles.json", AppContext.BaseDirectory);
		var edit = new GenerationConfig { Seed = 7 }; session.Edit(edit); edit.Seed = 9;
		session.Apply(); session.Save("Clone");
		var draft = session.Draft; draft.Seed = 10;
		var applied = session.Applied; applied.Seed = 11;
		var generated = session.GetApplied(); generated.Seed = 12;
		Program.True(session.Draft.Seed == 7 && session.Applied.Seed == 7, "Mutable draft or applied state leaked.");
		var profiles = session.Profiles;
		store.Catalog.Profiles[0].Config.Seed = 14;
		store.Catalog.Profiles[0].Name = "Leaked";
		session.Select(profiles[0].Id);
		Program.True(session.Draft.Seed == 7 && session.Profiles[0].Name == "Clone", "Store changed an in-memory profile.");
		session.Rename(profiles[0].Id, "Next");
		Program.True(profiles[0].Name == "Clone" && session.Profiles[0].Name == "Next", "旧列表不能随档案修改而变化");
	}

	public static void MapperCopiesDefaultsAndMapsEveryPreset()
	{
		var defaults = new WorldSpec(); defaults.Terrain.LandBaseM = 33; defaults.Climate.RegionalScaleKm = 12;
		var config = new GenerationConfig { Seed = 19, Layout = ContinentLayout.Pangea, PlateCount = 24,
			SeaLevel = SeaLevelPreset.Low, Relief = TerrainReliefPreset.Gentle, Temperature = TemperaturePreset.Cold,
			Seasonality = SeasonalityPreset.Weak, Rainfall = RainfallPreset.Dry };
		var low = GenerationConfigMapper.CreateWorldSpec(config, defaults);
		Program.True(low.Seed == 19 && low.Layout == ContinentLayout.Pangea && low.Plate.PlateCount == 24
			&& low.Terrain.SeaLevelM == -100 && low.Terrain.VerticalScale == 14 && low.Climate.TemperatureOffset == -1
			&& low.Climate.SeasonalContrast == 0.5f && low.Climate.RainfallOffset == -1, "Low presets incorrect.");
		var standard = GenerationConfigMapper.CreateWorldSpec(new GenerationConfig(), defaults);
		Program.True(standard.Terrain.SeaLevelM == 0 && standard.Terrain.VerticalScale == 20 && standard.Climate.TemperatureOffset == 0
			&& standard.Climate.SeasonalContrast == 1 && standard.Climate.RainfallOffset == 0, "Standard presets incorrect.");
		config.SeaLevel = SeaLevelPreset.High; config.Relief = TerrainReliefPreset.Rugged; config.Temperature = TemperaturePreset.Hot;
		config.Seasonality = SeasonalityPreset.Strong; config.Rainfall = RainfallPreset.Wet;
		var high = GenerationConfigMapper.CreateWorldSpec(config, defaults);
		Program.True(high.Terrain.SeaLevelM == 100 && high.Terrain.VerticalScale == 26 && high.Climate.TemperatureOffset == 1
			&& high.Climate.SeasonalContrast == 1.5f && high.Climate.RainfallOffset == 1, "High presets incorrect.");
		high.Terrain.LandBaseM = 99; high.Climate.RegionalScaleKm = 4; high.OceanFloor.InitialOceanAgeMa = 1; high.Plate.MaxSpeed = 99;
		Program.True(defaults.Terrain.LandBaseM == 33 && defaults.Climate.RegionalScaleKm == 12 && defaults.OceanFloor.InitialOceanAgeMa != 1
			&& defaults.Plate.MaxSpeed != 99 && low.Terrain.LandBaseM == 33, "Mapper mutated or shared defaults.");
	}

	internal static void PresetsAllowCommentsAndRejectInvalidSections()
	{
		var spec = WorldPreset.Parse("{/* default */ \"Layout\":\"Pangea\", \"Climate\":{\"MonsoonStrength\":0.8,},}");
		Program.True(spec.Layout == ContinentLayout.Pangea && spec.Climate.MonsoonStrength == 0.8f
			&& spec.Seed == 42 && spec.Plate.PlateCount == new PlateSpec().PlateCount, "预设可省略字段并保留属性默认值");
		foreach (string invalid in new[] { "null", "{ \"Terrain\":null }", "{ \"Unknown\":0 }",
			"{ \"OceanFloor\":{ \"InitialOceanAgeMa\":-1 } }" })
			Program.Throws(() => WorldPreset.Parse(invalid), "非法世界预设不能用于生成");
	}

	internal static void ExistingProfilesRemainIndependent()
	{
		string directory = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		try
		{
			string path = Path.Combine(directory, "profiles.json");
			const string saved = """
				{"schemaVersion":1,"profiles":[{"id":"00000000-0000-0000-0000-000000000001",
				"name":"文明","createdUtc":"2026-01-01T00:00:00Z","updatedUtc":"2026-01-01T00:00:00Z",
				"config":{"seed":-15}}]}
				""";
			File.WriteAllText(path, saved);
			var wrong = new ConfigurationSession<GenerationConfig>(new FileProfileStore<GenerationConfig>(), "profiles.json", directory);
			Program.Throws(() => wrong.Save("不可覆盖"), "不同类型的配置档案不能相互覆盖");
			Program.True(File.ReadAllText(path) == saved, "读取错误不可改写文件");

			var store = new FileProfileStore<CivilizationConfig>();
			var session = new ConfigurationSession<CivilizationConfig>(store, "profiles.json", directory);
			session.Select(session.Profiles[0].Id);
			Program.True(session.Draft.Seed == -15 && session.Applied.Seed == 42, "兼容旧文明档案并保持应用状态");
			session.Edit(new CivilizationConfig { Seed = 123 });
			session.Rename(session.SelectedProfileId.Value, "保留种子");
			var profile = store.Import(path).Profiles[0];
			Program.True(profile.Config.Seed == -15 && profile.Name == "保留种子", "重命名不得泄漏配置引用");
		}
		finally { Directory.Delete(directory, recursive: true); }
	}

	public static void FileStoreRoundTripsAndFailedReplacePreservesOriginal()
	{
		string directory = Path.Combine(AppContext.BaseDirectory, "world-generation-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		try
		{
			string path = Path.Combine(directory, "profiles.json");
			var session = new ConfigurationSession<GenerationConfig>(new FileProfileStore<GenerationConfig>(), "profiles.json", directory);
			session.Save("Disk");
			string original = File.ReadAllText(path);
			var loaded = new ConfigurationSession<GenerationConfig>(new FileProfileStore<GenerationConfig>(), "profiles.json", directory);
			Program.True(loaded.Profiles.Count == 1 && loaded.Profiles[0].Name == "Disk", "Disk store roundtrip failed.");
			using (var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
			{
				if (OperatingSystem.IsWindows())
					Program.Throws(() => AtomicTextFile.Write(path, "replacement"), "Locked destination replaced.");
			}
			if (OperatingSystem.IsWindows()) Program.True(File.ReadAllText(path) == original, "Failed replacement changed original.");
			AtomicTextFile.Write(path, "broken");
			var broken = new ConfigurationSession<GenerationConfig>(new FileProfileStore<GenerationConfig>(), "profiles.json", directory);
			Program.Throws(() => broken.Save("Bad"), "Corrupt file overwritten.");
			Program.True(File.ReadAllText(path) == "broken", "Corrupt original was lost.");
		}
		finally { Directory.Delete(directory, recursive: true); }
	}

	public static void SessionsResolveRelativeProfilePaths()
	{
		string root = Path.Combine(AppContext.BaseDirectory, "injected-game-root");
		string relativePath = Path.Combine("userdata", "configs", "profiles.json");
		string resolvedPath = Path.Combine(root, relativePath);
		var generationStore = new MemoryStore();
		var generation = new ConfigurationSession<GenerationConfig>(generationStore, relativePath, root);
		generation.Save("Relative");
		Program.True(generationStore.ReadPath == resolvedPath && generationStore.WritePath == resolvedPath,
			"Generation session must resolve relative requests using the injected root.");
		var civilizationStore = new CivilizationStore();
		var civilization = new ConfigurationSession<CivilizationConfig>(civilizationStore, relativePath, root);
		civilization.Save("Relative");
		Program.True(civilizationStore.ReadPath == resolvedPath && civilizationStore.WritePath == resolvedPath,
			"Civilization session must resolve relative requests using the injected root.");

		foreach (string invalid in new[] { resolvedPath, "../outside.json" })
		{
			var rejectedStore = new MemoryStore();
			var rejected = new ConfigurationSession<GenerationConfig>(rejectedStore, invalid, root);
			Program.True(rejected.LoadProblem != null && rejectedStore.ReadPath == null,
				"Invalid application paths must not reach low-level storage.");
			Program.Throws(() => rejected.Save("Invalid"), "Rejected config paths must remain unwritable.");
			var rejectedCivilizationStore = new CivilizationStore();
			var rejectedCivilization = new ConfigurationSession<CivilizationConfig>(rejectedCivilizationStore, invalid, root);
			Program.True(rejectedCivilization.LoadProblem != null && rejectedCivilizationStore.ReadPath == null,
				"Invalid civilization paths must not reach low-level storage.");
			Program.Throws(() => rejectedCivilization.Save("Invalid"), "Rejected civilization paths must remain unwritable.");
		}
	}

	sealed class CivilizationStore : IFileStorage<ProfileCatalog<CivilizationConfig>>
	{
		internal string ReadPath;
		internal string WritePath;

		public ProfileCatalog<CivilizationConfig> Import(string path, IFileImportObserver observer = null,
			CancellationToken cancellation = default)
		{
			ReadPath = path;
			return new();
		}

		public void Export(string path, ProfileCatalog<CivilizationConfig> document) => WritePath = path;
	}

	sealed class MemoryStore : IFileStorage<ProfileCatalog<GenerationConfig>>
	{
		public ProfileCatalog<GenerationConfig> Catalog = new();
		public int Writes;
		public bool FailWrite;
		public bool FailLoad;
		public string ReadPath;
		public string WritePath;
		public ProfileCatalog<GenerationConfig> Import(string path, IFileImportObserver observer = null, CancellationToken cancellation = default)
		{
			ReadPath = path;
			if (FailLoad) throw new InvalidDataException("Broken catalog");
			return Catalog;
		}
		public void Export(string path, ProfileCatalog<GenerationConfig> catalog)
		{
			WritePath = path;
			if (FailWrite) throw new IOException("Write refused");
			Writes++; Catalog = catalog;
		}
	}
}
