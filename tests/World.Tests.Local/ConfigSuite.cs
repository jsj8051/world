using System.Collections.Generic;

namespace World.Tests;

internal sealed class ConfigSuite : ITestSuite
{
	public string Name => "config";
	public int Order => 80;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("Generation config defaults", GenerationConfigStructureTests.DefaultsAndEnumSelectionsAreValid),
		new TestCase("Generation config plate bounds", GenerationConfigStructureTests.PlateCountEnforcesApprovedBounds),
		new TestCase("Generation config unknown enums", GenerationConfigStructureTests.UnknownEnumValuesAreRejected),
		new TestCase("Generation profile metadata", GenerationConfigStructureTests.ProfileRequiresIdentityNameAndValidConfig),
		new TestCase("Generation catalog uniqueness", GenerationConfigStructureTests.CatalogEnforcesVersionAndUniqueProfiles),
		new TestCase("Generation JSON structure", GenerationConfigStructureTests.JsonRequiresCompleteKnownFields),
		new TestCase("Generation structure boundaries", GenerationConfigStructureTests.AdditionalStructureBoundariesAreEnforced),
		new TestCase("配置草稿采用领域默认值和校验规则", GenerationConfigLogicTests.DraftUsesConfigDefaultsAndValidation),
		new TestCase("Config defaults applied and dirty gate", GenerationConfigLogicTests.DefaultsStartAppliedAndEditsRequireExplicitApply),
		new TestCase("Config named profile lifecycle", GenerationConfigLogicTests.ProfileNamingSelectionAndDeletionRemainSeparateFromApply),
		new TestCase("Config failed storage rollback", GenerationConfigLogicTests.StoreFailuresDoNotPartiallyCommitSession),
		new TestCase("Config damaged catalog protection", GenerationConfigLogicTests.InvalidCatalogIsProtectedButTemporaryGenerationWorks),
		new TestCase("Config copy isolation", GenerationConfigLogicTests.SessionClonesAllInboundAndOutboundData),
		new TestCase("Config parameter mapping", GenerationConfigLogicTests.MapperCopiesDefaultsAndMapsEveryPreset),
		new TestCase("默认世界参数的读取与校验", GenerationConfigLogicTests.PresetsAllowCommentsAndRejectInvalidSections),
		new TestCase("命名配置兼容与跨类型保护", GenerationConfigLogicTests.ExistingProfilesRemainIndependent),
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
