using System;
using System.Diagnostics;
using Godot;
using World.Data;
using World.Logic;
using World.Render;

namespace World.Tests;

/// <summary>
/// 全链冒烟：用真实 H3 网格跑一次 <see cref="StaticWorldGenerator"/>，打印气候链读数与耗时。
/// 不进默认测试表（依赖 H3 原生库）；手动跑：
/// <code>dotnet run --project tests/World.Tests.Local -- --world 3</code>
/// </summary>
static class WorldSmoke
{
	public static void Run(int res, bool printCsv = false)
	{
		var spec = new WorldSpec();
		var sw = Stopwatch.StartNew();
		var sim = MapSamples.Generate(res, spec);
		sw.Stop();

		var facts = sim.Facts;
		int n = facts.EnvironmentByCell.Count;
		Console.WriteLine($"cells={n} build={sw.ElapsedMilliseconds} ms");
		var types = new int[256];
		foreach (var cell in facts.EnvironmentByCell)
			if (cell.Koppen is { } climate) types[(byte)climate]++;
		foreach (var type in Enum.GetValues<BiomeType>())
			Console.WriteLine($"{type}={types[(byte)type]}");
		Console.WriteLine($"wind mean|c| surface={MeanAnnualSpeed(facts, WindKind.Surface):F2}"
			+ $" low={MeanAnnualSpeed(facts, WindKind.Low):F2}"
			+ $" free={MeanAnnualSpeed(facts, WindKind.Free):F2}");
		double windHash = 0;
		for (int i = 0; i < n; i++)
			windHash += (i + 1) * (facts.Wind.Surface.Annual[i].X
				+ 3.0 * facts.Wind.Surface.Annual[i].Y + 7.0 * facts.Wind.Surface.Annual[i].Z);
		Console.WriteLine($"wind hash={windHash:R}");
		int riverCells = 0;
		foreach (int kind in facts.RiverTopology.NodeKind) if (kind >= 0) riverCells++;
		Console.WriteLine($"rivers cells={riverCells} outlets={facts.RiverTopology.Outlets.Count}");

		PrintWind(sim);
		CheckWindModeVariants(sim);
		CheckTectonicInfluence(sim);
		if (!printCsv) return;
		Console.WriteLine("CSV latitude,longitude,terrain,elevation,temperature,rainfall,seasons,wetSeason,koppen");
		for (int i = 0; i < n; i++)
		{
			var c = facts.EnvironmentByCell[i];
			Console.WriteLine(FormattableString.Invariant($"CSV {Lat(facts,i):F3},{Lon(facts,i):F3},{c.Terrain},{c.Elevation},{c.Temperature},{c.Rainfall},{c.Seasons},{c.WetSeason},{c.Koppen}"));
		}
	}

	static void PrintWind(IWorldFactsSource sim)
	{
		var facts = sim.Facts;
		Console.WriteLine("wind u (east+) by 10° band: Jan / Jul / annual");
		for (int band = 0; band <= 60; band += 10)
		{
			float jan = MeanEastward(facts, 0, band, band + 10);
			float jul = MeanEastward(facts, 6, band, band + 10);
			float annual = MeanEastward(facts, -1, band, band + 10);
			Console.WriteLine($"  {band,2}–{band + 10,2}°  Jan={jan:+0.000;-0.000}"
				+ $"  Jul={jul:+0.000;-0.000}  ann={annual:+0.000;-0.000}");
		}

		Console.WriteLine("wind u ocean-only by 10° band: Jan / Jul");
		for (int band = 0; band <= 60; band += 10)
		{
			float jan = MeanEastward(facts, 0, band, band + 10, oceanOnly: true);
			float jul = MeanEastward(facts, 6, band, band + 10, oceanOnly: true);
			Console.WriteLine($"  {band,2}–{band + 10,2}°  Jan={jan:+0.000;-0.000}  Jul={jul:+0.000;-0.000}");
		}

		int coastal = 0, reversed = 0, coastalLand = 0;
		for (int i = 0; i < facts.Wind.Surface.Annual.Length; i++)
		{
			if (!facts.FinalLand[i] || facts.FinalDistToCoast[i] != 1) continue;
			coastalLand++;
			var dir = facts.Ball.CellDirs[i];
			var north = Vector3.Up - dir * dir.Dot(Vector3.Up);
			if (north.LengthSquared() < 1e-9f) continue;
			north = north.Normalized();
			var east = dir.Cross(north).Normalized();

			bool eastCoast = false;
			foreach (int nb in facts.Ball.CellNeighbors[i])
			{
				if (facts.FinalLand[nb]) continue;
				var edge = facts.Ball.CellDirs[nb] - dir;
				float len = edge.Length();
				if (len > 1e-9f && edge.Dot(east) / len > 0.5f) { eastCoast = true; break; }
			}
			if (!eastCoast) continue;

			var jan = facts.Wind.Surface.VectorsAt(1)[i];
			var jul = facts.Wind.Surface.VectorsAt(7)[i];
			if (jan.LengthSquared() < 1e-6f || jul.LengthSquared() < 1e-6f) continue;

			coastal++;
			float cos = Math.Clamp(jan.Normalized().Dot(jul.Normalized()), -1f, 1f);
			if (MathF.Acos(cos) > 2f * MathF.PI / 3f) reversed++;
		}
		Console.WriteLine($"wind east-coast reversal ≥120°: {reversed} / {coastal} (coastal land={coastalLand})");
	}

	static float MeanEastward(WorldFacts facts, int month, float latMin, float latMax, bool oceanOnly = false)
	{
		double sum = 0;
		int count = 0;
		for (int i = 0; i < facts.Wind.Surface.Annual.Length; i++)
		{
			if (oceanOnly && facts.FinalLand[i]) continue;
			float lat = Lat(facts, i);
			if (lat < latMin || lat >= latMax) continue;
			var dir = facts.Ball.CellDirs[i];
			var north = Vector3.Up - dir * dir.Dot(Vector3.Up);
			if (north.LengthSquared() < 1e-9f) continue;
			north = north.Normalized();
			var east = dir.Cross(north).Normalized();
			var wind = facts.Wind.Surface.VectorsAt(month + 1)[i];
			sum += wind.Dot(east);
			count++;
		}
		return count > 0 ? (float)(sum / count) : 0f;
	}

	/// <summary>5° 纬度带的海格平均气压（NaN = 该带无海）。</summary>
	static void CheckWindModeVariants(IWorldFactsSource sim)
	{
		var mode = new WindMode(sim);
		mode.SetParameter(7);
		var densities = new float[3];
		for (int k = 0; k < 3; k++)
		{
			mode.SetVariant(k);
			float speed = sim.Facts.Wind.Get(mode.SelectedKind).SpeedAt(mode.SelectedMonth, 0);
			densities[k] = WindLineBuilder.DensityAt(speed);
			if (!float.IsFinite(densities[k])) throw new Exception($"{mode.SelectedKind} 风丝密度无效");
		}
		if (mode.VariantOptions == null || mode.VariantOptions.Count != 3)
			throw new Exception("风场变体轴应有 3 档");
		Console.WriteLine($"wind variants: {string.Join(" / ", mode.VariantOptions)}"
			+ $"  July densities={string.Join(" / ", densities)}");
	}

	/// <summary>风速在 res2 父格边界的粗糙度（跨边界 / 父格内）。1 附近 = 梯度连续。</summary>
	public static void ExportTerrainMap(int res)
	{
		var sim = MapSamples.Generate(res, new WorldSpec());
		int width = res >= 4 ? 4096 : 2048;
		Console.WriteLine($"terrain ppm={WritePpm(sim, new TerrainMode(sim), width, width / 2, $"terrain_res{res}.ppm")}");
	}

	static string WritePpm(IWorldFactsSource sim, MapMode mode, int width, int height, string name)
	{
		byte[] rgba = MapExporter.RenderPixels(sim, mode, width, height);
		string dir = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "map_exports");
		System.IO.Directory.CreateDirectory(dir);
		string ppm = System.IO.Path.Combine(dir, name);
		using (var file = System.IO.File.Create(ppm))
		{
			file.Write(System.Text.Encoding.ASCII.GetBytes($"P6\n{width} {height}\n255\n"));
			var rgb = new byte[width * height * 3];
			for (int i = 0, o = 0; i < rgba.Length; i += 4, o += 3)
			{
				rgb[o] = rgba[i];
				rgb[o + 1] = rgba[i + 1];
				rgb[o + 2] = rgba[i + 2];
			}
			file.Write(rgb);
		}
		return ppm;
	}

	/// <summary>构造影响场一致性：每个来源格自身可达，来源编号指回同通道来源，距离有限且非负。</summary>
	static void CheckTectonicInfluence(IWorldFactsSource sim)
	{
		var set = sim.Facts.Tectonic;
		int n = sim.Facts.Ball.CellDirs.Length;
		int sourceCount = 0;
		var channels = 0;
		foreach (TectonicChannel channel in Enum.GetValues<TectonicChannel>())
		{
			TectonicInfluenceField field = set.Get(channel);
			if (!set.Has(channel)) continue;
			channels++;
			sourceCount += field.Sources.Length;
			if (field.DistanceKm.Length != n || field.SourceIndex.Length != n)
				throw new Exception($"构造通道 {channel} 的场长度 ≠ 格数");
			for (int i = 0; i < n; i++)
			{
				if (field.SourceIndex[i] < 0) continue;
				if (field.SourceIndex[i] >= field.Sources.Length)
					throw new Exception($"构造通道 {channel} 的来源下标越界");
				if (field.Sources[field.SourceIndex[i]].Channel != channel)
					throw new Exception($"构造通道 {channel} 的来源通道不符");
				if (!float.IsFinite(field.DistanceKm[i]) || field.DistanceKm[i] < 0f)
					throw new Exception($"构造通道 {channel} 的距离非法");
			}
			for (int k = 0; k < field.Sources.Length; k++)
			{
				int cell = field.Sources[k].SideCell;
				if (field.SourceIndex[cell] < 0)
					throw new Exception($"构造通道 {channel} 的来源格 {cell} 自身不可达");
			}
		}
		Console.WriteLine($"tectonic sources={sourceCount} channels={channels}");
	}

	/// <summary>某一档风的全球平均年均风速（0–1 代理量）。</summary>
	static float MeanAnnualSpeed(WorldFacts facts, WindKind kind)
	{
		var set = facts.Wind.Get(kind);
		double sum = 0;
		for (int i = 0; i < set.AnnualSpeed.Length; i++) sum += set.AnnualSpeed[i];
		return set.AnnualSpeed.Length > 0 ? (float)(sum / set.AnnualSpeed.Length) : 0f;
	}

	static float Lat(WorldFacts facts, int i) =>
		MathF.Asin(Math.Clamp(facts.Ball.CellDirs[i].Y, -1f, 1f)) * 180f / MathF.PI;

	static float Lon(WorldFacts facts, int i) =>
		MathF.Atan2(facts.Ball.CellDirs[i].Z, facts.Ball.CellDirs[i].X) * 180f / MathF.PI;
}
