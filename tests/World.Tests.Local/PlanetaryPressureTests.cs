using System;
using System.Linq;
using System.Threading;
using Godot;
using World.Data;
using World.Logic;

namespace World.Tests;

static class PlanetaryPressureTests
{
	const double RadiansPerDegree = Math.PI / 180.0;

	public static void EquinoctialBackgroundIsSymmetricWithAlternatingBelts()
	{
		var background = new PlanetaryPressureBackground(0);
		int ridges = 0, troughs = 0;
		double ridgeLatitude = 0, troughLatitude = 0;
		for (int sample = 0; sample <= 900; sample++)
		{
			double latitude = sample * 0.1 * RadiansPerDegree;
			double pressure = background.EvaluateHpa(latitude);
			Program.Near(pressure, background.EvaluateHpa(-latitude), 1e-10, "分点背景必须南北对称");
			Program.True(pressure > 980 && pressure < 1040, "地球背景气压应处于合理量级");
			if (sample == 0 || sample == 900) continue;
			double left = background.EvaluateHpa(latitude - 0.1 * RadiansPerDegree);
			double right = background.EvaluateHpa(latitude + 0.1 * RadiansPerDegree);
			if (pressure > left && pressure >= right) { ridges++; ridgeLatitude = sample * 0.1; }
			if (pressure < left && pressure <= right) { troughs++; troughLatitude = sample * 0.1; }
		}
		Program.True(ridges == 1 && ridgeLatitude is > 20 and < 35, "每半球只应有一条副热带高压带");
		Program.True(troughs == 1 && troughLatitude is > 50 and < 65, "每半球只应有一条副极地低压带");
		Program.True(background.EvaluateHpa(0) < background.EvaluateHpa(10 * RadiansPerDegree), "赤道应为局部低压");
		Program.True(background.EvaluateHpa(90 * RadiansPerDegree) > background.EvaluateHpa(70 * RadiansPerDegree),
			"极地应高于副极地低压带");
	}

	public static void SeasonalMigrationMirrorsHemispheresAndIsSmoothAtPoles()
	{
		var spec = new ClimateSpec();
		double displacement = spec.ObliquityDeg * RadiansPerDegree * spec.PressureBeltShiftFactor;
		var summer = new PlanetaryPressureBackground(displacement);
		var winter = new PlanetaryPressureBackground(-displacement);
		var equinox = new PlanetaryPressureBackground(0);
		Program.True(summer.TropicalTroughLatitudeDeg is > 5 and < 10, "地球夏至热带低压带应北移约 7°");
		Program.Near(winter.TropicalTroughLatitudeDeg, -summer.TropicalTroughLatitudeDeg, 1e-12, "相反季节中心应镜像");
		double center = summer.TropicalTroughLatitudeDeg * RadiansPerDegree;
		Program.True(summer.EvaluateHpa(center) < summer.EvaluateHpa(center - RadiansPerDegree)
			&& summer.EvaluateHpa(center) < summer.EvaluateHpa(center + RadiansPerDegree), "报告的中心必须是实际热带低压极小值");
		const double step = 1e-6;
		for (int sample = -900; sample <= 900; sample++)
		{
			double latitude = sample * 0.1 * RadiansPerDegree;
			Program.Near(summer.EvaluateHpa(latitude), winter.EvaluateHpa(-latitude), 1e-9,
				"相反赤纬与相反纬度的背景必须镜像");
			if (Math.Abs(sample) == 900) continue;
			double leftSlope = (summer.EvaluateHpa(latitude) - summer.EvaluateHpa(latitude - step)) / step;
			double rightSlope = (summer.EvaluateHpa(latitude + step) - summer.EvaluateHpa(latitude)) / step;
			Program.True(Math.Abs(leftSlope - rightSlope) < 0.01, "气压及其一阶导数应连续，不能出现纬度节点接缝");
		}
		foreach (int hemisphere in new[] { -1, 1 })
		{
			double pole = hemisphere * Math.PI / 2;
			Program.Near(summer.EvaluateHpa(pole), equinox.EvaluateHpa(pole), 1e-10, "季移不能在极点截断或移动极点");
			double slope = (summer.EvaluateHpa(pole) - summer.EvaluateHpa(pole - hemisphere * step)) / step;
			Program.True(Math.Abs(slope) < 0.01, "轴对称背景在两极的纬向导数应收敛到零");
		}
	}

	public static void PressureFieldUsesContinuousBackgroundAndSolarSeason()
	{
		var grid = BuildOceanGrid();
		var spec = new ClimateSpec();
		var model = PressureFieldModel.Create(grid, spec, CoarseLayer.Identity(grid));
		var temperature = Enumerable.Repeat(20f, grid.Count).ToArray();
		var pressure = new float[grid.Count];
		foreach (var month in MonthlyInsolation.BuildYear(spec.Months, spec.ObliquityDeg))
		{
			var background = new PlanetaryPressureBackground(month.DeclinationRad * (double)spec.PressureBeltShiftFactor);
			model.BuildMonth(temperature, month.DeclinationRad, pressure);
			for (int cell = 0; cell < grid.Count; cell++)
				Program.Near(pressure[cell], (float)background.EvaluateHpa(grid.LatRad(cell)), 0,
					"均匀月温下，生产气压必须使用新的连续背景，不能继续走固定地球表");
			Program.Near(model.LastBeltShiftDeg, background.TropicalTroughLatitudeDeg, 1e-6,
				"中心纬度诊断应与实际背景一致");
		}
	}

	public static void WindRespondsToRotationWithoutInventedBackgroundScaling()
	{
		var grid = BuildOceanGrid();
		var temperature = Enumerable.Repeat(20f, grid.Count).ToArray();
		float[] expectedPressure = null;
		var cases = new[] { (Speed: 0f, Prograde: true), (Speed: 0.5f, Prograde: true),
			(Speed: 1f, Prograde: true), (Speed: 2f, Prograde: true), (Speed: 1f, Prograde: false) };
		var winds = new Vector3[cases.Length][];
		for (int index = 0; index < cases.Length; index++)
		{
			var spec = new ClimateSpec { RotationSpeed = cases[index].Speed, Prograde = cases[index].Prograde };
			var pressure = new float[grid.Count];
			PressureFieldModel.Create(grid, spec, CoarseLayer.Identity(grid)).BuildMonth(temperature, 0f, pressure);
			expectedPressure ??= pressure;
			for (int cell = 0; cell < grid.Count; cell++)
				Program.Near(pressure[cell], expectedPressure[cell], 0, "地球标定背景不能暗中套用未验证的自转缩放");
			var geometry = DiagnosticWindModel.BuildGeometry(grid, spec);
			var zonalGradient = new Vector3[grid.Count];
			var regionalGradient = new Vector3[grid.Count];
			DiagnosticWindModel.BuildGradients(geometry, grid.Count, pressure, new float[grid.Count], zonalGradient, regionalGradient);
			var result = DiagnosticWindModel.Compute(geometry, grid, spec, zonalGradient, regionalGradient, CancellationToken.None);
			winds[index] = result.Surface;
			foreach (var wind in new[] { result.Surface, result.Low, result.Free })
				for (int cell = 0; cell < grid.Count; cell++)
					Program.True(wind[cell].IsFinite() && wind[cell].Length() <= 1.0001f
						&& Math.Abs(wind[cell].Dot(grid.Dirs[cell])) < 1e-5f, "各自转情形的风均应切向、有限且有界");
		}
		foreach (int cell in new[] { 10 * 12, 18 * 12 }) // 24°S / 24°N，同经度。
		{
			var north = TangentField.NorthTangent(grid.Dirs[cell]);
			var east = TangentField.EastTangent(grid.Dirs[cell], north);
			Program.Near(winds[0][cell].Dot(east), 0, 1e-6, "零自转风场不应保留科氏偏转");
			Program.True(winds[2][cell].Dot(east) < -0.01, "默认地球自转的两半球低纬都应为东风");
			Program.Near(winds[4][cell].Dot(east), -winds[2][cell].Dot(east), 1e-6, "逆转应反转纬向偏转");
			Program.Near(winds[4][cell].Dot(north), winds[2][cell].Dot(north), 1e-6, "逆转不改变经向下坡分量");
			double slowTurn = Math.Abs(winds[1][cell].Dot(east) / winds[1][cell].Dot(north));
			double defaultTurn = Math.Abs(winds[2][cell].Dot(east) / winds[2][cell].Dot(north));
			double fastTurn = Math.Abs(winds[3][cell].Dot(east) / winds[3][cell].Dot(north));
			Program.True(slowTurn < defaultTurn && defaultTurn < fastTurn, "自转变快应通过科氏力增加相对经向压力梯度的偏转角");
		}
	}

	static ClimateGrid BuildOceanGrid()
	{
		const int rows = 29, columns = 12;
		var directions = new Vector3[rows * columns];
		var neighbors = new int[directions.Length][];
		for (int row = 0; row < rows; row++)
		{
			float latitude = (-84f + row * 6f) * MathF.PI / 180f;
			for (int column = 0; column < columns; column++)
			{
				int cell = row * columns + column;
				float longitude = column * 2f * MathF.PI / columns;
				directions[cell] = new Vector3(MathF.Cos(latitude) * MathF.Cos(longitude), MathF.Sin(latitude),
					MathF.Cos(latitude) * MathF.Sin(longitude));
				neighbors[cell] = new[] { row * columns + (column + columns - 1) % columns,
					row * columns + (column + 1) % columns, (row > 0 ? row - 1 : row) * columns + column,
					(row < rows - 1 ? row + 1 : row) * columns + column };
			}
		}
		return ClimateGrid.FromArrays(directions, neighbors, new bool[directions.Length],
			new float[directions.Length], neighborKm: 670.0);
	}
}
