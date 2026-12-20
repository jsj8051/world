using System;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

/// <summary>在真实生产网格上重放月压，并检查区域冷热交换经过整条平滑链后的响应。</summary>
static class PressureResponseAudit
{
	public static int Run()
	{
		var spec = new WorldSpec { Seed = 42, Layout = ContinentLayout.Earthlike };
		Console.WriteLine("[PRESSURE-RESPONSE] Generating H3 res4 through the production sculpting pipeline...");
		var simulation = new WorldGenSimulation(4, 2f);
		var (plate, terrain) = simulation.PrepareInitialSurface(spec, CancellationToken.None);
		var sculpting = new WorldSculptingGeneration(simulation.Ball, plate, terrain, spec);
		var candidate = sculpting.PrepareNext(CancellationToken.None);
		sculpting.Commit(candidate);
		simulation.Publish(candidate.Presentation);
		var facts = simulation.Facts;
		var grid = ClimateGrid.From(simulation.Ball, simulation.Terrain, facts.SeaLevelM);
		var coarse = CoarseLayer.Parent(simulation.Ball, 2);
		var model = PressureFieldModel.Create(grid, spec.Climate, coarse);
		var insolation = MonthlyInsolation.BuildYear(facts.TemperatureMonthlyC.Length, spec.Climate.ObliquityDeg);
		var seaLevel = new float[grid.Count];
		var pressure = new float[grid.Count];
		double replayError = 0;
		for (int month = 0; month < insolation.Length; month++)
		{
			PressureTemperatureInput.BuildMonth(grid, spec.Climate, facts.TemperatureMonthlyC[month], seaLevel);
			model.BuildMonth(seaLevel, insolation[month].DeclinationRad, pressure);
			for (int cell = 0; cell < grid.Count; cell++)
			{
				replayError = Math.Max(replayError, Math.Abs(pressure[cell] - facts.PressureMonthlyHpa[month][cell]));
				Program.True(float.IsFinite(pressure[cell]), "真实月压包含非有限值");
			}
			foreach (var kind in new[] { WindKind.Surface, WindKind.Low, WindKind.Free })
			{
				var wind = facts.Wind.Get(kind).Monthly[month];
				for (int cell = 0; cell < grid.Count; cell++)
					Program.True(wind[cell].IsFinite() && wind[cell].Length() <= 1.0001f
						&& Math.Abs(wind[cell].Dot(grid.Dirs[cell])) < 1e-4f,
						$"真实网格 {kind} 风必须切向、有限且有界");
			}
		}
		Program.Near(replayError, 0, 0, "串行重放必须与生产并行月压逐位一致");

		// 在原有海陆分布上只改变正常月温输入，保留默认背景和 res2→res4 平滑链。
		var uniform = Enumerable.Repeat(20f, grid.Count).ToArray();
		var originalTemperature = new float[grid.Count];
		var swappedTemperature = new float[grid.Count];
		for (int cell = 0; cell < grid.Count; cell++)
		{
			float longitude = MathF.Atan2(grid.Dirs[cell].Z, grid.Dirs[cell].X);
			float anomaly = 10f * MathF.Cos(longitude);
			originalTemperature[cell] = 20f + anomaly;
			swappedTemperature[cell] = 20f - anomaly;
		}
		var reference = new float[grid.Count];
		var original = new float[grid.Count];
		var swapped = new float[grid.Count];
		model.BuildMonth(uniform, 0f, reference);
		model.BuildMonth(originalTemperature, 0f, original);
		model.BuildMonth(swappedTemperature, 0f, swapped);
		double warmSum = 0, coldSum = 0, swappedWarmSum = 0, swappedColdSum = 0, symmetryError = 0;
		int warmCount = 0, coldCount = 0;
		for (int cell = 0; cell < grid.Count; cell++)
		{
			symmetryError = Math.Max(symmetryError, Math.Abs(original[cell] + swapped[cell] - 2f * reference[cell]));
			float latitude = grid.LatDeg(cell);
			if (latitude < 30f || latitude > 50f) continue;
			float longitude = MathF.Abs(MathF.Atan2(grid.Dirs[cell].Z, grid.Dirs[cell].X) * 180f / MathF.PI);
			if (longitude < 15f)
			{
				warmSum += original[cell] - reference[cell];
				swappedWarmSum += swapped[cell] - reference[cell];
				warmCount++;
			}
			if (longitude > 165f)
			{
				coldSum += original[cell] - reference[cell];
				swappedColdSum += swapped[cell] - reference[cell];
				coldCount++;
			}
		}
		Program.True(warmCount > 100 && coldCount > 100, "真实网格冷热区域取样不足");
		Program.True(warmSum / warmCount < -1 && coldSum / coldCount > 1,
			"粗层平滑和上采样后，实际暖区应降压、冷区应升压");
		Program.True(swappedWarmSum / warmCount > 1 && swappedColdSum / coldCount < -1,
			"真实网格中只交换温度，气压响应位置必须交换");
		Program.True(symmetryError < 0.001, "真实网格温差反号后的气压响应不对称");
		double landMaskIndependenceError = VerifyPressureIndependentOfLandMask(grid, spec.Climate, coarse,
			originalTemperature, original, reference);
		VerifyBackgroundWindBelts(grid, spec.Climate, reference);
		Console.WriteLine($"[PRESSURE-RESPONSE] H3 res4 cells={grid.Count}, Earthlike seed=42, replay error={replayError:E2} hPa");
		Console.WriteLine($"[PRESSURE-RESPONSE] warm region ({warmCount} cells) {warmSum / warmCount:F3} -> {swappedWarmSum / warmCount:F3} hPa");
		Console.WriteLine($"[PRESSURE-RESPONSE] cold region ({coldCount} cells) {coldSum / coldCount:F3} -> {swappedColdSum / coldCount:F3} hPa");
		Console.WriteLine($"[PRESSURE-RESPONSE] removing every coast changes final pressure by at most {landMaskIndependenceError:E2} hPa");
		Console.WriteLine($"[PRESSURE-RESPONSE] swap symmetry error={symmetryError:E2} hPa; 12 months / 3 wind sets finite, tangent and bounded. PASS");
		return 0;
	}

	static double VerifyPressureIndependentOfLandMask(ClimateGrid grid, ClimateSpec spec, CoarseLayer coarse,
		float[] temperature, float[] expectedRegionalPressure, float[] expectedUniformPressure)
	{
		var allLand = ClimateGrid.FromArrays(grid.Dirs, grid.Neighbors,
			Enumerable.Repeat(true, grid.Count).ToArray(), grid.HeightM, grid.RadiusKm, grid.NeighborKm);
		var model = PressureFieldModel.Create(allLand, spec, coarse);
		var uniform = Enumerable.Repeat(20f, grid.Count).ToArray();
		var reference = new float[grid.Count];
		var regional = new float[grid.Count];
		model.BuildMonth(uniform, 0f, reference);
		model.BuildMonth(temperature, 0f, regional);
		double maxError = 0;
		for (int cell = 0; cell < grid.Count; cell++)
		{
			maxError = Math.Max(maxError, Math.Abs(regional[cell] - expectedRegionalPressure[cell]));
			maxError = Math.Max(maxError, Math.Abs(reference[cell] - expectedUniformPressure[cell]));
		}
		Program.Near(maxError, 0, 0,
			"真实网格固定海平面等效月温与几何，仅改变海陆分布时，最终气压必须逐位一致");
		return maxError;
	}

	static void VerifyBackgroundWindBelts(ClimateGrid grid, ClimateSpec spec, float[] backgroundPressure)
	{
		var geometry = DiagnosticWindModel.BuildGeometry(grid, spec);
		var backgroundGradient = new Vector3[grid.Count];
		var regionalGradient = new Vector3[grid.Count];
		DiagnosticWindModel.BuildGradients(geometry, grid.Count, backgroundPressure, new float[grid.Count],
			backgroundGradient, regionalGradient);
		var wind = DiagnosticWindModel.Compute(geometry, grid, spec, backgroundGradient, regionalGradient, CancellationToken.None);
		var bands = new[] { (Name: "trade", Lower: 10f, Upper: 20f, Sign: -1),
			(Name: "westerly", Lower: 35f, Upper: 50f, Sign: 1),
			(Name: "polar easterly", Lower: 70f, Upper: 80f, Sign: -1) };
		foreach (var band in bands)
		{
			var sum = new double[2];
			var count = new int[2];
			for (int cell = 0; cell < grid.Count; cell++)
			{
				float latitude = grid.LatDeg(cell);
				float absoluteLatitude = Math.Abs(latitude);
				if (absoluteLatitude < band.Lower || absoluteLatitude > band.Upper) continue;
				int hemisphere = latitude < 0 ? 0 : 1;
				sum[hemisphere] += wind.Low[cell].Dot(geometry.East[cell]);
				count[hemisphere]++;
			}
			for (int hemisphere = 0; hemisphere < 2; hemisphere++)
				Program.True(count[hemisphere] > 100 && band.Sign * sum[hemisphere] / count[hemisphere] > 0.01,
					$"真实 H3 背景梯度生成的 {band.Name} 风带方向不正确");
			Console.WriteLine($"[PLANETARY-BACKGROUND] {band.Name} low-wind eastward S/N={sum[0] / count[0]:F3}/{sum[1] / count[1]:F3}");
		}
	}
}
