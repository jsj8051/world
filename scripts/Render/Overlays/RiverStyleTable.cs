using System;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using World.Logic;

namespace World.Render;

internal readonly record struct RiverStyleAnchor(int Cell, int Grade, bool Mouth = false);

/// <summary>每个河道锚点占一个浮点纹素，RGB 存水色，A 存屏幕线宽。纹素次序与河网一起固定。</summary>
internal sealed class RiverStyleTable(WorldFacts facts, RiverStyleAnchor[] anchors)
{
	static readonly Color TrunkColor = new(0.047f, 0.22f, 0.30f);
	static readonly Color TributaryColor = new(0.093f, 0.29f, 0.37f);
	static readonly Color DryBedColor = new(0.48f, 0.46f, 0.40f);
	static readonly Color MouthColor = new(0.20f, 0.62f, 0.60f);

	internal MapTextureData PrepareMonth(int month, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		var (width, height) = MapTextureData.CellSize(anchors.Length);
		var pixels = new byte[width * height * 4 * sizeof(float)];
		var values = MemoryMarshal.Cast<byte, float>(pixels);
		for (int i = 0; i < anchors.Length; i++)
		{
			if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
			var anchor = anchors[i];
			double flow = facts.Rivers.DischargeM3s(anchor.Cell, month);
			bool dry = flow == 0 || (facts.Rivers.IsSeasonal(anchor.Cell) && flow < RiverNetwork.MappedMeanDischargeM3s);
			var color = dry ? DryBedColor : anchor.Mouth ? MouthColor : WetColor(anchor.Cell);
			values[i * 4] = color.R;
			values[i * 4 + 1] = color.G;
			values[i * 4 + 2] = color.B;
			values[i * 4 + 3] = anchor.Mouth ? 0f : RiverDisplayHierarchy.Width(anchor.Grade, flow);
		}
		return new MapTextureData(width, height, pixels);
	}

	Color WetColor(int cell) => (RiverGraph.RiverNodeKind)facts.RiverTopology.NodeKind[cell] switch
	{
		RiverGraph.RiverNodeKind.Trunk or RiverGraph.RiverNodeKind.Confluence or RiverGraph.RiverNodeKind.Outlet => TrunkColor,
		_ => TributaryColor,
	};
}
