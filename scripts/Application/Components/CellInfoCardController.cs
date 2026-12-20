using World.Application.MapViewing;
using World.Data;
using World.Logic;
using World.Render;

namespace World.Application.Components;

internal static class CellInfoCardController
{
	internal static MapSelectionContent DescribeSelection(PickedCell? picked, MapMode mode,
		IWorldFactsSource factsSource)
	{
		if (picked is not PickedCell cell) return null;

		string bandName = ElevationBands.Name(ElevationBands.Of(cell.ElevM));
		WorldFacts facts = factsSource?.Facts;
		CrustCellDetails crust = facts == null || mode is not CrustMode ? null : CrustCellQuery.Read(facts, cell.Index);
		var content = CellInfoCardFormatter.Describe(cell, bandName, crust);
		var rivers = facts?.Rivers;
		if (rivers == null || !rivers.IsRiver[cell.Index] || rivers.MonthlyDischargeM3s.Length == 0) return content;
		int month = mode?.SelectedMonth ?? 0;
		string period = month == 0 ? "年均" : $"{month} 月平均";
		double flow = rivers.DischargeM3s(cell.Index, month);
		return content with { Summary = content.Summary + $"\n{period}流量    {flow:G4} m³/s" };
	}
}
