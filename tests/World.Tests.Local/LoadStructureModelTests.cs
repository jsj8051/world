using System;
using System.Threading;
using World.Application.Configuration;
using World.Application.Pages;
using World.Application.Storage;
using World.Data.Configuration;
using World.Data.Generation;

namespace World.Tests;

internal static class LoadStructureModelTests
{
	sealed class Store : IFileStorage<ProfileCatalog<GenerationConfig>>
	{
		public ProfileCatalog<GenerationConfig> Import(string path, IFileImportObserver observer = null,
			CancellationToken cancellation = default) => new();
		public void Export(string path, ProfileCatalog<GenerationConfig> document) { }
	}

	sealed class Actions : IGenerationConfigPageActions
	{
		public int Starts;
		public void StartGeneration(GenerationConfig config)
		{
			Starts++;
			if (Starts == 1) throw new InvalidOperationException("start failed");
		}
		public void BackToMainMenu() { }
	}

	public static void GenerationFailureReleasesGate()
	{
		var actions = new Actions();
		var controller = new GenerationConfigController(new ConfigurationSession<GenerationConfig>(new Store(), "profiles.json", AppContext.BaseDirectory), actions);
		Program.True(controller.PrepareGeneration(), "Initial generation must be allowed.");
		controller.CommitGeneration();
		Program.True(!controller.IsStarting && actions.Starts == 1 && controller.StatusIsError && controller.Status == "start failed",
			"Failed navigation must release the gate and keep the error.");
		Program.True(controller.PrepareGeneration(), "Failed generation must be retryable.");
		controller.CommitGeneration();
		controller.CommitGeneration();
		Program.True(actions.Starts == 2 && controller.IsStarting && !controller.PrepareGeneration(), "Retry must start only one generation.");
		controller.OnHidden();
		controller.CommitGeneration();
		Program.True(!controller.PrepareGeneration() && !controller.StatusIsError && actions.Starts == 2,
			"Late actions must not reopen a page that has exited.");
	}
}
