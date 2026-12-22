using System;
using World.Data;

namespace World.Logic;

/// <summary>随生成地图保留实际布局、选择与参数。读取参数时给出独立副本。</summary>
public sealed class WorldGenerationSettings
{
	readonly WorldSpec _spec;
	public StaticTerrainStyle Preset { get; }
	public ContinentLayout Layout { get; }
	public int Seed => _spec.Seed;
	internal bool UsesAutomaticLayout => _spec.Layout == ContinentLayout.Auto;
	public WorldAlgorithms Algorithms => _spec.Algorithms;
	public GenerationRecord Record { get; private set; }
	internal WorldGenerationSettings ForPublication() => new(_spec, Preset, Layout);

	internal void Attach(GenerationRecord record)
	{
		if (Record != null) throw new InvalidOperationException("不能改写已发布的生成记录");
		Record = record ?? throw new ArgumentNullException(nameof(record));
	}

	public WorldSpec Parameters => _spec.Copy();

	internal WorldGenerationSettings(WorldSpec ownedSpec, StaticTerrainStyle preset, ContinentLayout layout)
		=> (_spec, Preset, Layout) = (ownedSpec, preset, layout);
}

/// <summary>固定参数与布局。各步骤在目标反查时独立绑定。</summary>
internal sealed class WorldGenerationPlan
{
	internal WorldGenerationSettings Settings { get; }

	internal WorldGenerationPlan(WorldSpec draft, StaticTerrainStyle style)
	{
		ArgumentNullException.ThrowIfNull(draft);
		var spec = draft.Copy();
		spec.Algorithms = GenerationPresets.Expand(style, spec.Algorithms);
		if (!Enum.IsDefined(spec.Layout)) throw new ArgumentOutOfRangeException(nameof(spec.Layout), $"板块/陆块布局未登记 {spec.Layout}");
		Settings = new WorldGenerationSettings(spec, style, ContinentLayouts.Resolve(spec));
	}
}
