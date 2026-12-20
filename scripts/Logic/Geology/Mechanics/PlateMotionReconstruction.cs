using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.Data;

namespace World.Logic;

/// <summary>将板内粗节点的转角还原到材料格。板界已逐格求解，保持其接触速度。</summary>
internal sealed class PlateMotionReconstruction
{
	readonly record struct Link(int Cell, float Weight);
	readonly int[] _owners, _offsets;
	readonly Link[] _links;
	readonly double[] _areas;
	readonly int _passes, _blocks;
	internal PlateMechanicalPartition Partition { get; }

	internal PlateMotionReconstruction(PlateMechanicalMesh mesh, IReadOnlyList<int> owners, CancellationToken cancellation)
	{
		_owners = owners.ToArray();
		_areas = mesh.Area;
		Partition = new PlateMechanicalPartition(mesh, _owners, cancellation);
		int levels = mesh.Ball.Res - PlateMechanicalMesh.InteriorResolution;
		if (levels <= 0) return;

		// 每次六邻域交换的均方步长约为 3/4 格距²，重建半径取约半个粗节点间距。
		_passes = (int)Math.Min(128, Math.Ceiling((Math.Pow(7, levels) - 1) / 3));
		int count = _owners.Length;
		_blocks = Math.Clamp(count / 16384, 1, Math.Min(System.Environment.ProcessorCount, 8));
		_offsets = new int[count + 1];
		_links = new Link[checked(2 * mesh.Edges.Length)];
		int cursor = 0;
		for (int cell = 0; cell < count; cell++)
		{
			if ((cell & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			// 同序保存双向交换权重，板界格不参与，避免将转角跨板传播。
			if (!Partition.Boundary[cell])
			{
				foreach (int other in mesh.Ball.CellNeighbors[cell])
				{
					if (Partition.Boundary[other]) continue;
					double area = Math.Min(_areas[cell], _areas[other]);
					_links[cursor++] = new(other, (float)(area / (8 * _areas[cell])));
				}
			}
			_offsets[cell + 1] = cursor;
		}
	}

	internal bool Matches(IReadOnlyList<int> owners) => owners.SequenceEqual(_owners);

	internal PlateDeformationMotion Resolve(Vector3[] turns, int plateCount, CancellationToken cancellation)
	{
		cancellation.ThrowIfCancellationRequested();
		if (_passes == 0)
			return new PlateDeformationMotion(_owners, _areas, Partition.NodeOfCell, turns, plateCount);

		int count = _owners.Length;
		var current = new Vector3[count];
		var next = new Vector3[count];
		var cells = new int[count];
		for (int i = 0; i < count; i++)
		{
			cells[i] = i;
			current[i] = turns[Partition.NodeOfCell[i]];
		}
		for (int pass = 0; pass < _passes; pass++)
		{
			cancellation.ThrowIfCancellationRequested();
			if (_blocks == 1) Exchange(0);
			else Parallel.For(0, _blocks, Exchange);
			(current, next) = (next, current);
		}
		return new PlateDeformationMotion(_owners, _areas, cells, current, plateCount);

		void Exchange(int block)
		{
			int end = (block + 1) * count / _blocks;
			for (int cell = block * count / _blocks; cell < end; cell++)
			{
				Vector3 turn = current[cell];
				float x = 0, y = 0, z = 0;
				for (int k = _offsets[cell]; k < _offsets[cell + 1]; k++)
				{
					var link = _links[k];
					var other = current[link.Cell];
					x += (other.X - turn.X) * link.Weight;
					y += (other.Y - turn.Y) * link.Weight;
					z += (other.Z - turn.Z) * link.Weight;
				}
				next[cell] = turn + new Vector3(x, y, z);
			}
		}
	}
}
