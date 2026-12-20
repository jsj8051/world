using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;

namespace World.Logic;

/// <summary>沿地表采样来源搬运洋龄。初始海床自带参考深度，洋中脊新生地表从零龄冷却。</summary>
internal sealed class OceanCooling(EvolutionSpec spec)
{
	readonly double _initial = spec.InitialOceanAgeMa;
	readonly double _step = spec.StepYears / 1e6;
	readonly double _maximum = spec.MaxCoolingAgeMa;
	readonly double _coefficient = spec.CoolingDepthMPerSqrtMa;
	readonly double _transitionDepthM = Math.Max(1, -.5 * spec.NewOceanElevationM);

	internal OceanThermalState Advance(WorldSculptingState source, IReadOnlyList<int> samples,
		IReadOnlyList<CrustType> crust, float[] heights, CancellationToken cancellation)
	{
		var previous = source.ModuleStates.Find<OceanThermalState>();
		var columns = new OceanThermalState.Column[samples.Count];
		for (int cell = 0; cell < columns.Length; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			int sample = samples[cell];
			if (crust[cell] != CrustType.Oceanic) continue;
			if (sample < 0 || source.Surface.CrustTypes[sample] != CrustType.Oceanic)
			{
				columns[cell] = new OceanThermalState.Column(0, 0);
				continue;
			}
			var old = previous?.Columns[sample] ?? InitialColumn(source.Surface, sample);
			var current = old with { AgeMa = old.AgeMa + _step };
			columns[cell] = current;
			heights[cell] -= (float)(current.CoolingFraction * _coefficient * (Math.Sqrt(Math.Min(_maximum, current.AgeMa))
				- Math.Sqrt(Math.Min(_maximum, current.ReferenceAgeMa))));
		}
		return new OceanThermalState(columns);
	}

	// 初始陆架和陆坡覆盖了部分深洋基准。用原始水深近似热沉降份额，随材料保存，
	// 避免海底被沉积抬升或沟弧压低时追溯修改过去的冷却量。
	OceanThermalState.Column InitialColumn(SculptingSurfaceState surface, int cell)
	{
		double depth = surface.SeaLevelM - surface.BaseHeightM[cell];
		double t = Math.Clamp(depth / _transitionDepthM, 0, 1);
		return new(_initial, _initial, t * t * (3 - 2 * t));
	}
}
