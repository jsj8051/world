using System;
using System.Linq;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

static class PressureResponseTests
{
	const int Cells = 64;
	const float ReferenceC = 20f;

	public static void PressureFollowsLocalTemperatureWhenLocationsSwap()
	{
		var grid = BuildLatitudeRing(withLand: true);
		var model = PressureFieldModel.Create(grid, new ClimateSpec(), CoarseLayer.Identity(grid));
		var reference = BuildPressure(model, Enumerable.Repeat(ReferenceC, Cells).ToArray());
		var temperature = RegionalTemperatures();
		var original = BuildPressure(model, temperature);
		var swapped = BuildPressure(model, temperature.Select(value => 2f * ReferenceC - value).ToArray());

		// 每半圈含一块大陆和一片海洋；陆、海各自都有同纬一热一冷的取样点。
		foreach (var (warm, cold) in new[] { (12, 44), (28, 60) })
		{
			Program.True(original[warm] < reference[warm] - 1f && original[cold] > reference[cold] + 1f,
				$"同纬暖格 {warm} 应降压、冷格 {cold} 应升压，不能用整带海陆温差替代");
			Program.True(swapped[warm] > reference[warm] + 1f && swapped[cold] < reference[cold] - 1f,
				"只交换温度，升降压位置必须随之交换");
		}
		for (int cell = 0; cell < Cells; cell++)
			Program.Near(original[cell] + swapped[cell], 2f * reference[cell], 2e-4,
				"温差反号后热力响应应反号，背景与静态修正应保持原值");
	}

	public static void OceanTemperatureDifferencesProducePressureResponse()
	{
		var grid = BuildLatitudeRing(withLand: false);
		var model = PressureFieldModel.Create(grid, new ClimateSpec(), CoarseLayer.Identity(grid));
		var uniform = Enumerable.Repeat(ReferenceC, Cells).ToArray();
		var reference = BuildPressure(model, uniform);
		var regional = BuildPressure(model, RegionalTemperatures());
		Program.True(regional[12] < reference[12] - 1f && regional[44] > reference[44] + 1f,
			"没有陆地的纬带也应保留海洋自身的冷热位置");
	}

	public static void UniformWarmingDoesNotChangeRegionalPressure()
	{
		var grid = BuildLatitudeRing(withLand: true);
		var model = PressureFieldModel.Create(grid, new ClimateSpec(), CoarseLayer.Identity(grid));
		var temperature = RegionalTemperatures();
		var original = BuildPressure(model, temperature);
		var warmed = BuildPressure(model, temperature.Select(value => value + 7f).ToArray());
		for (int cell = 0; cell < Cells; cell++)
			Program.Near(warmed[cell], original[cell], 1e-4,
				"全带同步增温不改变相对温差，不应另造区域气压响应");
	}

	public static void UniformTemperatureDoesNotCreateCoastalPressureCenters()
	{
		var grid = BuildLatitudeRing(withLand: true);
		var model = PressureFieldModel.Create(grid, new ClimateSpec(), CoarseLayer.Identity(grid));
		var uniform = Enumerable.Repeat(ReferenceC, Cells).ToArray();
		var year = MonthlyInsolation.BuildYear(12, 23.44f);
		foreach (var month in year)
		{
			var pressure = new float[Cells];
			model.BuildMonth(uniform, month.DeclinationRad, pressure);
			for (int cell = 0; cell < Cells; cell++)
				Program.Near(pressure[cell], pressure[0], 1e-4,
					"没有区域温差时，同纬气压不能因大陆东西侧位置形成静态高压中心");
		}
	}

	public static void PressureFollowsLongitudeShiftOfTemperature()
	{
		const int shift = 8;
		var grid = BuildLatitudeRing(withLand: true);
		var model = PressureFieldModel.Create(grid, new ClimateSpec(), CoarseLayer.Identity(grid));
		var temperature = RegionalTemperatures();
		var original = BuildPressure(model, temperature);
		var shiftedTemperature = Enumerable.Range(0, Cells)
			.Select(cell => temperature[(cell + Cells - shift) % Cells]).ToArray();
		var shifted = BuildPressure(model, shiftedTemperature);
		Program.True(original.Max() - original.Min() > 2f, "取样应包含明确的热力高低压结构");
		for (int cell = 0; cell < Cells; cell++)
			Program.Near(shifted[cell], original[(cell + Cells - shift) % Cells], 0.001,
				"固定海岸、沿经度移动温差时，气压结构必须跟随温差平移");
	}

	public static void RetiredAsymmetrySettingsRemainReadable()
	{
		var grid = BuildLatitudeRing(withLand: true);
		var temperature = RegionalTemperatures();
		float[] expected = null;
		foreach (string legacySettings in new[]
		{
			"{\"Climate\":{\"PressureAsymGain\":0,\"PressureAsymSmoothKm\":300}}",
			"{\"Climate\":{\"PressureAsymGain\":6,\"PressureAsymSmoothKm\":300}}",
			"{\"Climate\":{\"PressureAsymGain\":60,\"PressureAsymSmoothKm\":3000}}",
		})
		{
			var restored = World.Params.WorldParams.ReadJson(legacySettings, out var readProblems);
			Program.True(restored != null && readProblems.Count == 0, "旧副高定位参数不能导致整个配置文件被拒绝");
			var model = PressureFieldModel.Create(grid, restored.Climate, CoarseLayer.Identity(grid));
			var pressure = BuildPressure(model, temperature);
			expected ??= pressure;
			for (int cell = 0; cell < Cells; cell++)
				Program.Near(pressure[cell], expected[cell], 0, "旧副高定位参数必须失效，不能继续影响气压");
			string exported = World.Params.WorldParams.ToJson(restored, out var writeProblems);
			Program.True(writeProblems.Count == 0 && !exported.Contains("PressureAsymGain")
				&& !exported.Contains("PressureAsymSmoothKm"), "新配置不能继续导出失效的副高定位参数");
		}
	}

	public static void ThermalResponseDoesNotDependOnCoastDistance()
	{
		var coastal = BuildLatitudeRing(withLand: true);
		Program.True(coastal.DistToCoast[12] > coastal.DistToCoast[23], "取样必须同时包含深内陆与沿海格");
		var ocean = BuildLatitudeRing(withLand: false);
		var allLand = ClimateGrid.FromArrays(coastal.Dirs, coastal.Neighbors,
			Enumerable.Repeat(true, Cells).ToArray(), coastal.HeightM,
			coastal.RadiusKm, coastal.NeighborKm);
		var temperature = RegionalTemperatures();
		var reference = Enumerable.Repeat(ReferenceC, Cells).ToArray();
		float[] coastalResponse = null;
		foreach (var grid in new[] { coastal, ocean, allLand })
		{
			var model = PressureFieldModel.Create(grid, new ClimateSpec(), CoarseLayer.Identity(grid));
			var uniformPressure = BuildPressure(model, reference);
			var regionalPressure = BuildPressure(model, temperature);
			var response = regionalPressure.Zip(uniformPressure, (regional, uniform) => regional - uniform).ToArray();
			coastalResponse ??= response;
			Program.True(response[12] < -1f && response[44] > 1f,
				"有海岸、纯海洋和全陆世界都必须响应自身的区域冷热差异");
			for (int cell = 0; cell < Cells; cell++)
				Program.Near(response[cell], coastalResponse[cell], 2e-4,
					"相同温差和几何的热力响应不能因距海距离、海陆标签或缺少海岸而改变");
		}
	}

	public static void RetiredCoastDistanceSettingRemainsReadable()
	{
		var grid = BuildLatitudeRing(withLand: true);
		var temperature = RegionalTemperatures();
		float[] expected = null;
		foreach (float legacyLength in new[] { 1f, 1000f, 1000000f })
		{
			string json = "{\"Climate\":{\"ContinentalityLengthKm\":" + legacyLength.ToString("R",
				System.Globalization.CultureInfo.InvariantCulture) + "}}";
			var restored = World.Params.WorldParams.ReadJson(json, out var readProblems);
			Program.True(restored != null && readProblems.Count == 0, "旧距海参数不能导致整个配置文件被拒绝");
			var model = PressureFieldModel.Create(grid, restored.Climate, CoarseLayer.Identity(grid));
			var pressure = BuildPressure(model, temperature);
			expected ??= pressure;
			for (int cell = 0; cell < Cells; cell++)
				Program.Near(pressure[cell], expected[cell], 0, "旧距海参数必须失效，不能暗中改变热力响应");
			string exported = World.Params.WorldParams.ToJson(restored, out var writeProblems);
			Program.True(writeProblems.Count == 0 && !exported.Contains("ContinentalityLengthKm"),
				"重新导出的配置不能保留失效的距海调节项");
		}
	}

	public static void PersistentRegionalTemperatureSurvivesAnnualMean()
	{
		var grid = BuildLatitudeRing(withLand: true);
		var spec = new ClimateSpec { ObliquityDeg = 0f, AlbedoCoolingC = 0f };
		var regional = new MonthlyClimate();
		regional.Compute(grid, spec, RegionalTemperatures(), coastalWarmth: null, seed: 7);
		var uniform = new MonthlyClimate();
		uniform.Compute(grid, spec, Enumerable.Repeat(ReferenceC, Cells).ToArray(), coastalWarmth: null, seed: 7);
		for (int month = 0; month < regional.MonthCount; month++)
		{
			Program.Near(regional.MonthTempC[month][12], 30f, 1e-4, "暖区全年无季节异常");
			Program.Near(regional.MonthTempC[month][44], 10f, 1e-4, "冷区全年无季节异常");
			Program.True(regional.MonthPressureHpa[month][12] < uniform.MonthPressureHpa[month][12] - 1f
				&& regional.MonthPressureHpa[month][44] > uniform.MonthPressureHpa[month][44] + 1f,
				"长期区域温差不能因其全年持续存在而被扣除");
		}
		Program.True(regional.AnnualPressureHpa[12] < uniform.AnnualPressureHpa[12] - 1f
			&& regional.AnnualPressureHpa[44] > uniform.AnnualPressureHpa[44] + 1f,
			"年均气压必须保留长期暖区低压和冷区高压响应");
	}

	static float[] RegionalTemperatures() => Enumerable.Range(0, Cells)
		.Select(cell => ReferenceC + (cell < Cells / 2 ? 10f : -10f)).ToArray();

	static float[] BuildPressure(PressureFieldModel model, float[] temperature)
	{
		var pressure = new float[temperature.Length];
		model.BuildMonth(temperature, declinationRad: 0f, pressure);
		return pressure;
	}

	static ClimateGrid BuildLatitudeRing(bool withLand)
	{
		var dirs = new Vector3[Cells];
		var neighbors = new int[Cells][];
		var land = new bool[Cells];
		float latitude = MathF.PI / 4f;
		for (int cell = 0; cell < Cells; cell++)
		{
			float longitude = cell * 2f * MathF.PI / Cells;
			dirs[cell] = new Vector3(MathF.Cos(latitude) * MathF.Cos(longitude), MathF.Sin(latitude),
				MathF.Cos(latitude) * MathF.Sin(longitude));
			neighbors[cell] = new[] { (cell + Cells - 1) % Cells, (cell + 1) % Cells };
			land[cell] = withLand && cell % (Cells / 2) < 24;
		}
		return ClimateGrid.FromArrays(dirs, neighbors, land, new float[Cells], neighborKm: 440.0);
	}
}
