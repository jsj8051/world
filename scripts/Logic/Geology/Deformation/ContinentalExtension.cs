using System;
using System.Collections.Generic;
using System.Threading;
using World.Data;

namespace World.Logic;

/// <summary>按未覆盖面积分配伸展。已识别的陆际裂带由两岸供给，板内散开由本格材料直接拉薄。</summary>
internal sealed class ContinentalExtension
{
	internal readonly record struct Transfer(int Shore, int Cell, double Strain)
	{
		// 供岸的累计剥蚀留在原足迹。新裂口只能用实际分到的基岩支撑面积。
		internal (double AreaKm2, double VolumeKm3) Allocate(ContinentalCrustColumn source, double totalStrain, double breakupKm)
		{
			double volume = source.VolumeKm3 * Strain / (1 + totalStrain);
			return (Math.Min(source.AreaKm2 * Strain, volume / breakupKm), volume);
		}
	}
	internal double[] ShoreStrain { get; }
	internal double[] LocalExpansion { get; }
	internal List<Transfer> Transfers { get; } = new();

	ContinentalExtension(int count)
	{
		ShoreStrain = new double[count];
		LocalExpansion = new double[count];
		Array.Fill(LocalExpansion, 1);
	}

	internal static ContinentalExtension Resolve(SculptingSurfaceState previous, double[] areas, double[] covered,
		SculptingCoverage.Opening?[] openings, SculptingCrustContact[] contacts, CancellationToken cancellation)
	{
		var result = new ContinentalExtension(areas.Length);
		for (int cell = 0; cell < areas.Length; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			double missing = areas[cell] - covered[cell];
			if (missing <= 1e-9 * areas[cell] || contacts[cell] == SculptingCrustContact.OceanSpreading) continue;
			if (openings[cell] is { } opening)
			{
				if (previous.CrustTypes[opening.First] != CrustType.Continental
					|| previous.CrustTypes[opening.Second] != CrustType.Continental) continue;
				contacts[cell] = SculptingCrustContact.ContinentalStretch;
				result.AddShore(opening.First, cell, .5 * missing / areas[opening.First]);
				result.AddShore(opening.Second, cell, .5 * missing / areas[opening.Second]);
			}
			else if (covered[cell] > 0)
			{
				// Scale only the existing continental fraction. Stretch changes footprint, never rock volume.
				result.LocalExpansion[cell] = areas[cell] / covered[cell];
			}
		}
		return result;
	}

	// 同一岸格可能供应多个缺口。按总需求分摊断裂前剩余的伸展量，保持基岩分配的分母与各份额一致。
	internal void LimitShoreStrain(IReadOnlyList<ContinentalCrustColumn> previous, double normalKm, double breakupKm)
	{
		if (Transfers.Count == 0) return;
		var scales = new Dictionary<int, double>();
		for (int i = 0; i < Transfers.Count; i++)
		{
			var transfer = Transfers[i];
			int shore = transfer.Shore;
			if (!scales.TryGetValue(shore, out double scale))
			{
				double available = previous == null ? normalKm / breakupKm - 1 : RemainingStrain(previous[shore], breakupKm);
				scale = Math.Min(1, available / ShoreStrain[shore]);
				scales.Add(shore, scale);
				ShoreStrain[shore] *= scale;
			}
			Transfers[i] = transfer with { Strain = transfer.Strain * scale };
		}
	}

	// 搬运和供岸后按实际到达的库存判断断裂。未能填满的部分保留为缺口，已有足迹不收缩。
	internal void ApplyLocalExpansion(ContinentalCrustColumn[] columns, double breakupKm)
	{
		for (int cell = 0; cell < columns.Length; cell++)
		{
			if (LocalExpansion[cell] <= 1) continue;
			var column = columns[cell];
			LocalExpansion[cell] = Math.Min(LocalExpansion[cell], 1 + RemainingStrain(column, breakupKm));
			columns[cell] = column with { AreaKm2 = column.AreaKm2 * LocalExpansion[cell] };
		}
	}

	static double RemainingStrain(ContinentalCrustColumn column, double breakupKm)
		=> column.AreaKm2 > 0 ? Math.Max(0, column.PreErosionBedrockKm3
			/ (column.AreaKm2 * breakupKm) - 1) : 0;

	void AddShore(int shore, int cell, double strain)
	{
		ShoreStrain[shore] += strain;
		Transfers.Add(new Transfer(shore, cell, strain));
	}
}
