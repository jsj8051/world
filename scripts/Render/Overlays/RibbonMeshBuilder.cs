using System;
using System.Collections.Generic;
using Godot;
using World.Utils;

namespace World.Render;

/// <summary>一对带状顶点共用的属性。UV.y 的正负由打包器写入。</summary>
internal readonly record struct RibbonSample(Vector3 Position, Vector3 Side, float U, Vector2 Parameters, Color Color);

/// <summary>按线段边界组织独立的 Godot 表面。长线跨批时共享接缝采样点，每个四边形只绘制一次。</summary>
internal sealed class RibbonMeshBuilder
{
	internal const int VertexLimit = 24576;
	readonly List<RibbonMeshData> _surfaces = new();
	readonly List<Vector3> _positions = new();
	readonly List<Vector3> _normals = new();
	readonly List<Vector2> _uvs = new();
	readonly List<Vector2> _parameters = new();
	readonly List<Color> _colors = new();
	readonly List<int> _indices = new();

	internal void AddStrip(int count, Func<int, RibbonSample> sample)
	{
		if (count < 2) return;
		if (_indices.Count == 0 || count > (VertexLimit - _positions.Count) / 2) Flush();
		for (int start = 0; start < count - 1;)
		{
			int pairs = Math.Min(count - start, VertexLimit / 2);
			SphericalRibbon.AppendQuadStrip(_indices, _positions.Count, pairs);
			for (int i = start; i < start + pairs; i++)
			{
				var vertex = sample(i);
				Append(vertex, -1f);
				Append(vertex, 1f);
			}
			start += pairs - 1;
			if (start < count - 1) Flush();
		}
	}

	internal void AddPoint(RibbonSample vertex)
	{
		if (_indices.Count > 0 || _positions.Count == VertexLimit) Flush();
		Append(vertex, 0f);
	}

	void Append(RibbonSample vertex, float lateral)
	{
		_positions.Add(vertex.Position);
		_normals.Add(vertex.Side);
		_uvs.Add(new Vector2(vertex.U, lateral));
		_parameters.Add(vertex.Parameters);
		_colors.Add(vertex.Color);
	}

	void Flush()
	{
		if (_positions.Count == 0) return;
		_surfaces.Add(new RibbonMeshData(_positions.ToArray(), _normals.ToArray(), _uvs.ToArray(),
			_parameters.ToArray(), _colors.ToArray(), _indices.Count == 0 ? null : _indices.ToArray()));
		_positions.Clear();
		_normals.Clear();
		_uvs.Clear();
		_parameters.Clear();
		_colors.Clear();
		_indices.Clear();
	}

	internal RibbonMeshData[] Finish()
	{
		Flush();
		return _surfaces.ToArray();
	}
}
