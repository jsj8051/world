using System;
using System.Collections.Generic;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>
/// 构造影响场：按通道分别做多源 Dijkstra，求逐格到最近边界侧的距离与来源编号。
/// 距离只在本侧板块且同壳型内传播 ⇒ 构造带不会漏到对侧，也不会从陆壳爬到同板块的洋壳；
/// 同一通道的多条边界共用一张场，最近来源胜出；不同通道互不影响。
/// </summary>
public static class TectonicInfluenceOps
{
	internal const double WorldSearchRadiusKm = 4000;
	static readonly int ChannelCount = Enum.GetValues<TectonicChannel>().Length;

	internal static TectonicInfluenceSet Build(Ball ball, PlateFacts plate)
	{
		var plateOfCell = plate.PlateOfCell;
		var crust = plate.Crust.Type;
		if (plateOfCell.Length != ball.CellIds.Length || crust.Length != ball.CellIds.Length)
			throw new ArgumentException("板块和壳型必须与网格等长", nameof(plate));

		var perChannel = new List<TectonicSource>[ChannelCount];
		foreach (var source in TectonicSourceOps.Enumerate(plate.Boundaries, plate.Crust, plate.Boundary))
		{
			int c = (int)source.Channel;
			(perChannel[c] ??= new List<TectonicSource>()).Add(source);
		}

		var fields = new TectonicInfluenceField[ChannelCount];
		for (int c = 0; c < ChannelCount; c++)
		{
			var channel = (TectonicChannel)c;
			List<TectonicSource> list = perChannel[c];
			if (list == null)
			{
				fields[c] = TectonicInfluenceField.Empty(channel);
				continue;
			}

			var seeds = new DistanceFieldOps.Seed[list.Count];
			for (int i = 0; i < list.Count; i++)
				seeds[i] = new DistanceFieldOps.Seed(list[i].SideCell, i);

			DistanceFieldOps.SeedField field = DistanceFieldOps.BuildSeeds(ball, seeds, WorldSearchRadiusKm,
				(i, j) => plateOfCell[j] == plateOfCell[i] && crust[j] == crust[i]);
			fields[c] = new TectonicInfluenceField(channel, ReadOnlyColumn.Own(list.ToArray()),
				ReadOnlyColumn.Own(field.DistKm), ReadOnlyColumn.Own(field.SeedId));
		}

		return new TectonicInfluenceSet(fields, plate.Boundaries);
	}
}
