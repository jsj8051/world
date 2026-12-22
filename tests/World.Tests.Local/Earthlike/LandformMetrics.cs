using System;
using System.IO;
using System.Linq;
using World.Logic;

namespace World.Tests;

/// <summary>只用成图后的高程、河流与流域识别地貌特征。各类独立计面积，同类重叠格只计一次。</summary>
internal static class LandformMetrics
{
	internal const string Columns = "levelUplandKm2,steepRimKm2,enclosedFloorKm2,lowBankKm2,mouthPlainKm2";
	const byte Upland = 1, Rim = 2, Floor = 4, Bank = 8, Mouth = 16;

	internal static string Measure(WorldFacts facts, string path, int[] pixels)
	{
		var height = facts.HeightM;
		var forms = new byte[height.Length];
		var area = facts.Ball.ExactCellAreasKm2;
		var totals = new double[5];
		for (int i = 0; i < height.Length; i++)
		{
			if (!facts.FinalLand[i]) continue;
			var neighbors = facts.Ball.CellNeighbors[i];
			float h = height[i] - facts.SeaLevelM;
			if (h >= 900 && neighbors.Count(j => Math.Abs(height[j] - height[i]) <= 90) >= 4)
			{
				forms[i] |= Upland;
				if (neighbors.Any(j => height[i] - height[j] >= 250)) forms[i] |= Rim;
			}
			if (h < 500 && facts.Rivers.DischargeM3s(i) >= 1000 && neighbors.All(j => facts.FinalLand[j]))
				foreach (int j in neighbors)
					if (height[j] > height[i] && height[j] - height[i] <= 30 && facts.EnvironmentByCell[j].Koppen.HasValue)
						forms[j] |= Bank;
		}
		foreach (int end in facts.Basins.Outlet)
		{
			if (!facts.Basins.TerminatesAtOcean[end])
			{
				if (HasMountainWalls(facts, end))
					foreach (int j in facts.Ball.CellNeighbors[end])
						if (facts.Basins.TerminalCell[j] == end && height[j] - height[end] <= 60)
							forms[j] |= Floor;
			}
			else if (facts.Basins.AreaKm2[facts.Basins.BasinId[end]] >= 150_000)
			{
				foreach (int bank in facts.Ball.CellNeighbors[end])
				foreach (int j in facts.Ball.CellNeighbors[bank])
					if (facts.FinalLand[j] && height[j] - facts.SeaLevelM <= 20) forms[j] |= Mouth;
			}
		}
		for (int i = 0; i < forms.Length; i++)
			for (int k = 0; k < totals.Length; k++)
				if ((forms[i] & (1 << k)) != 0) totals[k] += area[i];
		File.WriteAllBytes(path, Array.ConvertAll(pixels, i => forms[i]));
		return FormattableString.Invariant($"{totals[0]:F0},{totals[1]:F0},{totals[2]:F0},{totals[3]:F0},{totals[4]:F0}");
	}

	static bool HasMountainWalls(WorldFacts facts, int end)
	{
		float wall = Math.Max(facts.SeaLevelM + 900, facts.HeightM[end] + 450);
		int sides = 0;
		foreach (int i in facts.Ball.CellNeighbors[end])
			if (facts.Ball.CellNeighbors[i].Any(j => facts.HeightM[j] >= wall)) sides++;
		return sides >= 4;
	}
}
