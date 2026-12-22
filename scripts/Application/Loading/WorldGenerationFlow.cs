using System;
using World.Application.Generation;
using World.Data;
using World.Data.Generation;
using World.Infrastructure.Generation;

namespace World.Application.Loading;

/// <summary>把用户配置映射成生成规格：默认参数来自游戏目录的参数存档，不依赖页面节点。</summary>
internal static class WorldGenerationSpecs
{
	internal static WorldSpec Create(GenerationConfig config)
		=> GenerationConfigMapper.CreateWorldSpec(config, WorldPreset.Load());
}

/// <summary>一次世界生成的流水线：后台跑纯数据 Job，主线程轮询结果；取消由自己的令牌收起。</summary>
internal sealed class WorldGenerationFlow : LoadOperation<WorldGenerationResult>
{
	readonly WorldSpec _spec;
	readonly WorldGenerationOptions _options;

	internal WorldGenerationFlow(WorldSpec spec, WorldGenerationOptions options)
	{
		_spec = spec?.Copy() ?? throw new ArgumentNullException(nameof(spec));
		_options = options;
	}

	internal static WorldGenerationFlow CreateProduction(GenerationConfig config)
		=> new(WorldGenerationSpecs.Create(config), WorldGenerationPresets.Production);

	internal void Start()
	{
		var job = new WorldGenerationJob();
		StartJob(job, token => job.Run(_spec, _options, token));
	}

	protected override LoadFailure DescribeFailure(Exception error)
		=> new("GenerationError", "生成地理地图", error.Message);
}
