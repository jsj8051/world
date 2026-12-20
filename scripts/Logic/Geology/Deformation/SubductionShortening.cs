using System;
using System.Collections.Generic;
using System.Threading;
using Godot;
using World.Data;
using World.H3Grid;

namespace World.Logic;

/// <summary>洋壳下插时把陆缘前端的一部分基岩推入同一上盘，体积和足迹成对搬运。</summary>
internal sealed class SubductionShortening(Ball ball, PlateMovementResult movement, double[] areas)
{
	// 其余汇聚由下插消化。此比例是运动学近似，不将洋壳转为陆壳。
	const double Coupling = .25;
	const double MinimumReceivingCoverage = .6;
	readonly record struct Contact(double Area, Vector3 Direction);
	readonly Dictionary<int, Contact> _contacts = new();

	internal void RecordOceanFootprint(int cell, int lower, int upper, double oceanArea)
	{
		var surface = movement.Source.Surface;
		if (upper < 0 || surface.CrustTypes[upper] != CrustType.Continental
			|| surface.CrustTypes[lower] != CrustType.Oceanic || surface.PlateOfCell[upper] == surface.PlateOfCell[lower]) return;
		var direction = (Turn(lower) - Turn(upper)).Cross(ball.CellDirs[cell]);
		// 只计相向运动。共同转动、远离和纯走滑均不供给山根。
		if (direction.Dot(ball.CellDirs[upper] - ball.CellDirs[lower]) <= 0) return;
		var old = _contacts.GetValueOrDefault(cell);
		_contacts[cell] = new(old.Area + oceanArea, old.Direction + direction.Normalized() * (float)oceanArea);
	}

	Vector3 Turn(int cell) => movement.Deformation is { } local
		? local.NodeTurns[local.NodeOfCell[cell]]
		: PlateKinematics.TurnVector(movement.Rotations[movement.Source.Surface.PlateOfCell[cell]]);

	internal void TransferBedrock(ContinentalCrustColumn[] columns, int[] donors, double[] covered, CancellationToken cancellation)
	{
		if (_contacts.Count == 0) return;
		var surface = movement.Source.Surface;
		// 前缘地表的沉积物和卸载记录随地表搬运，本步只叠覆基岩。
		var transfers = new List<(int From, int To, double Area, double Volume)>();
		// 固定供给前的库存和上盘物源，避免同一轮接收的岩石再次被推送。
		foreach (var (cell, contact) in _contacts)
		{
			cancellation.ThrowIfCancellationRequested();
			var column = columns[cell];
			int plate = surface.PlateOfCell[donors[cell]];
			double overlap = Math.Min(covered[cell] - areas[cell], Math.Min(column.AreaKm2, contact.Area));
			if (overlap <= 1e-9 * areas[cell]) continue;
			double total = 0;
			foreach (int neighbor in ball.CellNeighbors[cell]) total += Weight(neighbor);
			if (total <= 0) continue;
			foreach (int neighbor in ball.CellNeighbors[cell])
			{
				double weight = Weight(neighbor);
				if (weight <= 0) continue;
				double area = Coupling * overlap * weight / total;
				transfers.Add((cell, neighbor, area, column.VolumeKm3 * area / column.AreaKm2));
			}

			double Weight(int neighbor)
			{
				int source = donors[neighbor];
				if (source < 0 || surface.PlateOfCell[source] != plate || surface.CrustTypes[source] != CrustType.Continental
					|| columns[neighbor].AreaKm2 < MinimumReceivingCoverage * areas[neighbor]) return 0;
				var step = (ball.CellDirs[neighbor] - ball.CellDirs[cell]).Normalized();
				double projection = Math.Max(0, step.Dot(contact.Direction));
				return projection * projection;
			}
		}
		foreach (var transfer in transfers)
		{
			Move(transfer.From, -transfer.Area, -transfer.Volume);
			Move(transfer.To, transfer.Area, transfer.Volume);
		}

		void Move(int cell, double area, double volume)
		{
			var old = columns[cell];
			columns[cell] = old with { AreaKm2 = old.AreaKm2 + area, VolumeKm3 = old.VolumeKm3 + volume };
		}
	}
}
