using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;

namespace World.Logic;

/// <summary>任务内的共享输入。只有区域分区需要时才预建区域场，单独绑定环流时可以延迟。</summary>
internal sealed class ClimateGeography(ClassifiedTerrain terrain)
{
	internal ClassifiedTerrain Terrain => terrain;
	internal ClimateGrid Grid { get; } = new(terrain.Geometry.Grid, terrain.Geometry.FinalLand);
	internal RegionalGeographyMap Regional { get; private set; }

	internal RegionalGeographyMap RequireRegional(CancellationToken token)
		=> Regional ??= RegionalGeography.Build(Grid, token);
}

internal delegate ClimateFacts CalculateClimate(ClimateGeography geography, CancellationToken token);
internal delegate ICirculation BindCirculation(ClimateGeography geography, ClimateFacts climate);

internal delegate CalculateClimate ClimateFactory(AlgorithmChoice rule, ClimateSpec spec, int seed);

/// <summary>每份可用实现表在创建时固定，任务间不共享可变登记状态。</summary>
internal sealed class ClimateModels
{
	readonly Dictionary<AlgorithmChoice, ClimateFactory> _factories = new();
	internal static ClimateModels Default { get; } = new(
		(new("regional"), RegionalClimateModel.Bind), (new("latitude"), LatitudeClimateModel.Bind));

	internal ClimateModels(params (AlgorithmChoice Rule, ClimateFactory Factory)[] models)
	{
		foreach (var (rule, factory) in models)
			_factories.Add(rule, factory ?? throw new ArgumentNullException(nameof(models)));
	}

	internal CalculateClimate Bind(AlgorithmChoice choice, ClimateSpec spec, int seed)
	{
		const string step = "气候/分区";
		choice.RequireVersionOne(step);
		return _factories.TryGetValue(choice, out var factory) ? factory(choice, spec, seed) : throw choice.Unknown(step);
	}
}

internal static class ClimateAlgorithms
{
	// v4 仅包含自转与倾角。未指定查看规则时按当前区域环流查看。
	internal static AlgorithmChoice DefaultViewingRule { get; } = new("regional");

	internal static BindCirculation BindCirculation(AlgorithmChoice choice)
	{
		const string step = "气候/环流";
		return choice.RequireVersionOne(step) switch
		{
			"regional" => (geography, climate) => RegionalCirculation.Bind(choice, geography, climate),
			"zonal" => (geography, climate) => ZonalCirculation.Bind(choice, geography, climate),
			_ => throw choice.Unknown(step),
		};
	}
}
