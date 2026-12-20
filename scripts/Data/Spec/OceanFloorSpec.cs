using System;

namespace World.Data;

/// <summary>用参考洋龄计算静态海盆的基准高程，单位为米。</summary>
public sealed class OceanFloorSpec
{
	public double InitialOceanAgeMa { get; set; } = 80;
	public double NewOceanElevationM { get; set; } = -2500;
	public double CoolingDepthMPerSqrtMa { get; set; } = 350;
	public double MaxCoolingAgeMa { get; set; } = 150;

	public void CopyTo(OceanFloorSpec target) => SpecCopy.CopyProperties(this, target);

	public void Validate()
	{
		if (!double.IsFinite(InitialOceanAgeMa) || InitialOceanAgeMa < 0)
			throw new ArgumentOutOfRangeException(nameof(InitialOceanAgeMa));
		if (!double.IsFinite(NewOceanElevationM))
			throw new ArgumentOutOfRangeException(nameof(NewOceanElevationM));
		if (!double.IsFinite(CoolingDepthMPerSqrtMa) || CoolingDepthMPerSqrtMa < 0)
			throw new ArgumentOutOfRangeException(nameof(CoolingDepthMPerSqrtMa));
		if (!double.IsFinite(MaxCoolingAgeMa) || MaxCoolingAgeMa <= 0)
			throw new ArgumentOutOfRangeException(nameof(MaxCoolingAgeMa));
	}

	internal double AbyssElevationM()
	{
		Validate();
		return NewOceanElevationM - CoolingDepthMPerSqrtMa * Math.Sqrt(Math.Min(InitialOceanAgeMa, MaxCoolingAgeMa));
	}
}
