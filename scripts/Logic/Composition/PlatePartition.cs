using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>陆壳生长前的固定板块划分。外部只可从同一份划分生成不同的陆壳。</summary>
internal sealed class PlatePartition
{
	readonly Ball _grid;
	readonly Plate[] _plates;
	readonly PlateFloodOps.Result _flood;

	internal PlatePartition(Ball ball, int seed, PlateSpec settings)
	{
		_grid = ball;
		_plates = PlateSeedOps.Build(seed, settings.PlateCount, settings.MinSpeed, settings.MaxSpeed);
		_flood = PlateFloodOps.Grow(ball, _plates, seed,
			settings.BoundaryAmplitude, settings.BoundaryWavelengthKm, settings.BoundaryOctaves);
	}

	internal GeneratedPlates Grow(int seed, PlateSpec settings, ContinentLayout layout, CrustGrowth growth)
	{
		var ball = _grid;
		var plates = _plates;
		var flood = _flood;
		var crust = PlateCrustOps.Build(ball, seed, settings, layout, flood.Owner, plates.Length,
			flood.Size, flood.Adjacency, growth);
		var boundaries = PlateBoundaryBuilder.Build(ball, flood.Owner, plates);
		var boundaryFields = PlateBoundaryFields.Build(ball, boundaries, crust, plates);
		var facts = new PlateFacts(ball, ReadOnlyColumn.Own(flood.Owner), ReadOnlyColumn.Own(plates), crust, boundaries, boundaryFields);
		return new GeneratedPlates(facts, layout);
	}
}
