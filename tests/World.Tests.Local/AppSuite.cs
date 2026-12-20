using System.Collections.Generic;

namespace World.Tests;

internal sealed class AppSuite : ITestSuite
{
	public string Name => "app";
	public int Order => 70;

	public IReadOnlyList<TestCase> Cases() => new[]
	{
		new TestCase("格心三角网覆盖完整球面", TerrainTopologyTests.SurfaceIsClosed),
		new TestCase("导入格序的专题图扇面与选中环重合", TerrainTopologyTests.CellSurfaceMatchesSelection),
		new TestCase("岸线、湖深和河流入水遵循世界快照", TerrainTopologyTests.WaterSurfacesFollowWorldFacts),
		new TestCase("显示河弯保留锚点和偏移上限", TerrainTopologyTests.ChannelAnchorsStayFixed),
		new TestCase("Viewer selection uses injected content and releases subscriptions", MapViewerTests.SelectionUsesInjectedContentAndReleasesSubscriptions),
		new TestCase("Viewer composition snapshots and validates registrations", MapViewerTests.CompositionSnapshotsRegistrationsAndRejectsInvalidInputs),
		new TestCase("Village layer is gated by session stage and map mode", VillageLayerTests.StageAndModeGateVisibility),
		new TestCase("Layer sources expose owner data without copying", VillageLayerTests.SourcesExposeOwnerData),
		new TestCase("Village dots reject the far hemisphere", VillageLayerTests.BackHemisphereIsOccluded),
		new TestCase("Layers keep one public data entry", VillageLayerTests.LayersExposeSingleUpdateEntry),
		new TestCase("File save accepts arbitrary caller data and relative paths", FilePersistenceComponentTests.SavesCallerDataAndRelativePath),
		new TestCase("File load returns caller type and forwards options", FilePersistenceComponentTests.LoadsCallerTypeAndForwardsOptions),
		new TestCase("File persistence rejects absolute and escaping paths", FilePersistenceComponentTests.RejectsAbsoluteAndEscapingPaths),
		new TestCase("File persistence rejects invalid dependencies", FilePersistenceComponentTests.RejectsInvalidDependencies),
		new TestCase("Models normalize game-root-relative paths", RelativePersistencePathTests.ModelsUseNormalizedRelativePaths),
		new TestCase("Catalog paths survive moving game root", RelativePersistencePathTests.CatalogPathsSurviveMovingGameRoot),
		new TestCase("Config sessions resolve game-relative profile paths", GenerationConfigLogicTests.SessionsResolveRelativeProfilePaths),
		new TestCase("Fixed game locations are relative", RelativePersistencePathTests.FixedGameLocationsAreRelative),
		new TestCase("PNG writer returns game-relative path", TerrainMapExportTests.PngWriterReturnsGameRelativePath),
		new TestCase("PNG writer errors use relative paths", TerrainMapExportTests.PngWriterFailureUsesRelativePath),
		new TestCase("PNG directory errors use relative paths", TerrainMapExportTests.PngWriterDirectoryFailureUsesRelativePath),
		new TestCase("File persistence preserves storage failures", FilePersistenceComponentTests.PreservesStorageFailures),
		new TestCase("页面生成失败释放重试门禁", LoadStructureModelTests.GenerationFailureReleasesGate),
		new TestCase("并行读取按块上报进度", MapRoundTripTests.ParallelReadReportsBlockProgress),
		new TestCase("浏览 Job 发出完成信号并装配事实", MapRoundTripTests.BrowseJobSignalsCompletionAndBuildsFacts),
		new TestCase("Browser loads then builds once before ticking", MapBrowserControllerTests.SuccessBuildsOnceBeforeTicking),
		new TestCase("Browser read failure stops polling", MapBrowserControllerTests.ReadFailureStopsPolling),
		new TestCase("Browser flow exceptions become failures", MapBrowserControllerTests.FlowExceptionsBecomeFailures),
		new TestCase("Browser build failures stop presentation", MapBrowserControllerTests.BuildFailuresStopPresentation),
		new TestCase("Browser Dispose and Back ignore late results", MapBrowserControllerTests.DisposeAndBackIgnoreLateResults),
		new TestCase("Browser closing stops build and ready ticks", MapBrowserControllerTests.ClosingStopsBuildAndReadyTicks),
		new TestCase("Browser propagates loading and build progress", MapBrowserControllerTests.ProgressPropagatesAcrossLoadingAndBuilding),
		new TestCase("Browser abandoned flow closes without building", MapBrowserControllerTests.AbandonedFlowClosesWithoutBuilding),
		new TestCase("进度条初始化并跟踪当前项", LoadProgressControllerTests.InitAndUpdateTrackCurrentStep),
		new TestCase("进度条夹紧当前项", LoadProgressControllerTests.UpdateClampsStepToTotal),
		new TestCase("进度条完成置满并忽略迟到更新", LoadProgressControllerTests.CompleteFillsAndStops),
		new TestCase("进度条拒绝非法总数", LoadProgressControllerTests.RejectsInvalidTotal),
		new TestCase("Map mode rejects invalid registration", MapModeControllerTests.RejectsInvalidModeLists),
		new TestCase("Map mode registration copies input", MapModeControllerTests.CopiesInputList),
		new TestCase("Map mode starts with existing settings", MapModeControllerTests.StartsWithFirstModeAndExistingParameters),
		new TestCase("Map mode selection bounds and notifications", MapModeControllerTests.ModeSelectionHonorsBoundsAndNotifiesAfterChange),
		new TestCase("Map mode axis bounds and notifications", MapModeControllerTests.ParameterAndVariantSelectionsHonorBounds),
		new TestCase("Map mode missing and empty options", MapModeControllerTests.MissingAndEmptyOptionsIgnoreSelections),
		new TestCase("Map mode settings survive mode switches", MapModeControllerTests.SwitchingModesRetainsIndependentSettings),
		new TestCase("组件编辑器表单往返", ComponentLogicTests.EditorFormRoundTrip),
		new TestCase("组件编辑器拒绝非法选项", ComponentLogicTests.EditorRejectsInvalidSelections),
		new TestCase("组件编辑器回填时静默", ComponentLogicTests.EditorSuppressesNotificationsWhileLoading),
		new TestCase("组件编辑器随机种子可复现", ComponentLogicTests.EditorRandomSeedIsSeeded),
		new TestCase("配置库选择确认流", ComponentLogicTests.ProfileSelectionConfirmationFlow),
		new TestCase("配置库命名对话框分流", ComponentLogicTests.ProfileNameDialogRoutesOperations),
		new TestCase("配置库删除确认流", ComponentLogicTests.ProfileDeleteConfirmationFlow),
		new TestCase("演化面板门禁矩阵", ComponentLogicTests.EvolutionPanelGating),
		new TestCase("演化面板解析与倍率", ComponentLogicTests.EvolutionPanelParsingAndSpeeds),
		new TestCase("格子信息卡格式化", ComponentLogicTests.CellInfoCardFormatting),
	};
}
