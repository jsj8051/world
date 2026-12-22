using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using World.H3Grid;
using World.Logic;
using World.Render;

namespace World.Tests;

/// <summary>在有实际流量的连续河段上测量干支流和入海口。湖区只统计年末实际被水淹没的格子。</summary>
internal static class RiverFormMetrics
{
	internal const string Columns = "seaMouths,shortMouths,adjacentMouthPairs,longMouths,topFiveKm,majorJunctions,multiCellLakes,lakeAreaKm2,largestLakeKm2,allSeaExits,farChannels,regionalChannels,nearChannels,seasonalChannels";

	internal static string Measure(WorldFacts facts)
	{
		var rivers = facts.Rivers;
		var dirs = facts.Ball.CellDirs;
		var length = new double[dirs.Length];
		var branches = new int[dirs.Length];
		var outlets = new List<double>();
		int junctions = 0, pairs = 0;
		foreach (int cell in Enumerable.Range(0, dirs.Length).Where(i => rivers.IsRiver[i])
			.OrderByDescending(i => facts.HeightM[i]))
		{
			int next = rivers.Downstream[cell];
			if (branches[cell] >= 2) junctions++;
			double reach = length[cell] + SpatialScale.DistanceKm(dirs[cell], dirs[next]);
			if (!facts.FinalLand[next])
			{
				outlets.Add(reach);
				foreach (int neighbor in facts.Ball.CellNeighbors[cell])
					if (neighbor < cell && rivers.IsRiver[neighbor] && !facts.FinalLand[rivers.Downstream[neighbor]]) pairs++;
			}
			else if (rivers.IsRiver[next])
			{
				length[next] = Math.Max(length[next], reach);
				if (reach >= 200) branches[next]++;
			}
		}
		double topFive = outlets.OrderByDescending(km => km).Take(5).DefaultIfEmpty().Average();
		return FormattableString.Invariant($"{outlets.Count},{outlets.Count(km => km < 150)},{pairs},{outlets.Count(km => km >= 1000)},{topFive:F1},{junctions}")
			+ MeasureLakes(facts) + MeasureVisibility(facts);
	}

	static string MeasureVisibility(WorldFacts facts)
	{
		var grades = RiverDisplayHierarchy.Build(facts);
		int exits = 0, seasonal = 0;
		for (int i = 0; i < grades.Length; i++)
		{
			int next = facts.Rivers.Downstream[i];
			if (next >= 0 && !facts.FinalLand[next]) exits++;
			if (facts.Rivers.IsSeasonal(i)) seasonal++;
			if (grades[i] < 0) continue;
			Program.True(facts.Rivers.IsRiver[i], "未成河的地块不应显示河道");
			if (facts.RiverTopology.DownstreamRiver[i] >= 0)
				Program.True(grades[next] >= grades[i], "可见支流在接入主干后不能中断");
		}
		return $",{exits},{grades.Count(g => g >= 2)},{grades.Count(g => g >= 1)},{grades.Count(g => g >= 0)},{seasonal}";
	}

	static string MeasureLakes(WorldFacts facts)
	{
		var lakes = facts.Lakes;
		var wet = new int[lakes.LakeCount];
		for (int i = 0; i < facts.FinalLand.Length; i++)
		{
			if (!facts.FinalLand[i] || facts.EnvironmentByCell[i].Koppen != null) continue;
			int lake = lakes.LakeOfBasin[lakes.DepressionIdOf[i]];
			wet[lake]++;
		}
		return FormattableString.Invariant($",{wet.Count(n => n > 1)},{lakes.AreaKm2.Sum():F0},{lakes.AreaKm2.DefaultIfEmpty().Max():F0}");
	}

	// 每条记录为起止经纬度、年均流量和入海标记。仅供离线制图。
	internal static void WriteChannels(string path, WorldFacts facts)
	{
		using var output = new BinaryWriter(File.Open(path, FileMode.CreateNew));
		var geo = facts.Ball.Geo;
		for (int i = 0; i < facts.FinalLand.Length; i++)
		{
			if (!facts.Rivers.IsRiver[i] || facts.EnvironmentByCell[i].Koppen == null) continue;
			int next = facts.Rivers.Downstream[i];
			output.Write(geo.LngDeg[i]);
			output.Write(geo.LatDeg[i]);
			output.Write(geo.LngDeg[next]);
			output.Write(geo.LatDeg[next]);
			output.Write((float)facts.Rivers.DischargeM3s(i));
			output.Write(!facts.FinalLand[next]);
		}
	}
}
