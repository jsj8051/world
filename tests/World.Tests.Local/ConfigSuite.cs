using System.Collections.Generic;

namespace World.Tests;

internal sealed class ConfigSuite : ITestSuite
{
	public string Name => "config";
	public int Order => 80;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("旧海盆设置兼容读取并只保存静态参数", GenerationConfigLogicTests.LegacyOceanSettingsPreserveBaseHeight),
		new TestCase("Generation config defaults", GenerationConfigStructureTests.DefaultsAndEnumSelectionsAreValid),
		new TestCase("Generation config plate bounds", GenerationConfigStructureTests.PlateCountEnforcesApprovedBounds),
		new TestCase("Generation config unknown enums", GenerationConfigStructureTests.UnknownEnumValuesAreRejected),
		new TestCase("Generation profile metadata", GenerationConfigStructureTests.ProfileRequiresIdentityNameAndValidConfig),
		new TestCase("Generation catalog uniqueness", GenerationConfigStructureTests.CatalogEnforcesVersionAndUniqueProfiles),
		new TestCase("Generation JSON structure", GenerationConfigStructureTests.JsonRequiresCompleteKnownFields),
		new TestCase("Generation structure boundaries", GenerationConfigStructureTests.AdditionalStructureBoundariesAreEnforced),
		new TestCase("通用配置状态委托领域策略", GenerationConfigLogicTests.ConfigurationDraftUsesDomainStrategy),
		new TestCase("Config defaults applied and dirty gate", GenerationConfigLogicTests.DefaultsStartAppliedAndEditsRequireExplicitApply),
		new TestCase("Config named profile lifecycle", GenerationConfigLogicTests.ProfileNamingSelectionAndDeletionRemainSeparateFromApply),
		new TestCase("Config failed storage rollback", GenerationConfigLogicTests.StoreFailuresDoNotPartiallyCommitSession),
		new TestCase("Config damaged catalog protection", GenerationConfigLogicTests.InvalidCatalogIsProtectedButTemporaryGenerationWorks),
		new TestCase("Config copy isolation", GenerationConfigLogicTests.SessionClonesAllInboundAndOutboundData),
		new TestCase("Config parameter mapping", GenerationConfigLogicTests.MapperCopiesDefaultsAndMapsEveryPreset),
		new TestCase("Retired wind switch remains readable", ProductionWindCheck.ReadsRetiredTrialProfile),
		new TestCase("Config atomic file persistence", GenerationConfigLogicTests.FileStoreRoundTripsAndFailedReplacePreservesOriginal),
		new TestCase("Export rejects null dependencies", TerrainMapExportTests.RejectsNullDependencies),
		new TestCase("Export rejects invalid dimensions", TerrainMapExportTests.RejectsInvalidDimensions),
		new TestCase("Export defaults match renderer", TerrainMapExportTests.DefaultsMatchRenderer),
		new TestCase("Export missing terrain does not write", TerrainMapExportTests.MissingTerrainDoesNotWrite),
		new TestCase("Export unready world does not write", TerrainMapExportTests.UnreadyWorldDoesNotWrite),
		new TestCase("Export delegates terrain pixels to writer", TerrainMapExportTests.ExportsTerrainPixelsThroughWriter),
		new TestCase("Export propagates writer failures", TerrainMapExportTests.WriterFailurePropagates),
	};
}
