namespace World.Data;

/// <summary>陆壳基岩（含山根）和独立的等密度固体沉积层。累计剥蚀量仅用于计算卸载，不属于库存。</summary>
internal readonly record struct ContinentalCrustColumn(double AreaKm2, double VolumeKm3, int ProvinceId,
	double SedimentKm3 = 0, double ErodedBedrockKm3 = 0)
{
	// 用于估算构造伸展，剥蚀卸载不等于张裂。此值不计入固体收支。
	internal double PreErosionBedrockKm3 => VolumeKm3 + ErodedBedrockKm3;
	internal double SolidVolumeKm3 => VolumeKm3 + SedimentKm3;
	internal double SurfaceLoadKm3 => SedimentKm3 - ErodedBedrockKm3;

	internal ContinentalCrustColumn Excavate(double volumeKm3)
	{
		double loose = System.Math.Min(SedimentKm3, volumeKm3);
		double rock = System.Math.Min(VolumeKm3, volumeKm3 - loose);
		return this with { SedimentKm3 = SedimentKm3 - loose, VolumeKm3 = VolumeKm3 - rock,
			ErodedBedrockKm3 = ErodedBedrockKm3 + rock };
	}

	// 以整格面积折算浮力异常，未覆盖部分不代表陆壳减薄。
	internal double ThicknessAnomalyKm(double normalKm, double cellAreaKm2)
	{
		double km = (VolumeKm3 - AreaKm2 * normalKm) / cellAreaKm2;
		return System.Math.Abs(km) > 1e-7 ? km : 0;
	}

	internal double ExcessThicknessKm(double normalKm, double cellAreaKm2)
		=> System.Math.Max(0, ThicknessAnomalyKm(normalKm, cellAreaKm2));
}
