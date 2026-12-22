using System.Threading;

namespace World.Logic;

/// <summary>区域地理仅在气候与环流请求间共享，不随水文结果发布。</summary>
internal sealed record ClimateResult(ClimateFacts Facts, ClimateGeography Geography)
{
	internal static ClimateResult Calculate(ClassifiedTerrain terrain, CalculateClimate calculate, CancellationToken token)
	{
		terrain.RequireGenerationInput();
		var geography = new ClimateGeography(terrain);
		var climate = calculate(geography, token);
		climate.ValidateTerrain(terrain);
		return new ClimateResult(climate, geography);
	}
}
