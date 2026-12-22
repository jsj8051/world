using System.Collections.Generic;
using Godot;

namespace World.Render;

/// <summary>图例描述当前视距的可见内容，收起面板后保留摘要。</summary>
public abstract record MapLegend(string Summary);

public enum LegendMark { Area, Arrow, SparseFlow, DenseFlow }

public readonly record struct LegendKey(string Label, Color Color, LegendMark Mark = LegendMark.Area);

public sealed record SymbolLegend(string Summary, IReadOnlyList<LegendKey> Keys) : MapLegend(Summary);

/// <summary>海陆共用一个数值轴。按当前模式的连续表面和等值线规则读取量程与线距。</summary>
public sealed record ScaleLegend(string Summary, ScalarScale Scale, string Quantity, string Unit, bool SplitLandSea, float? Interval)
	: MapLegend(Summary);
