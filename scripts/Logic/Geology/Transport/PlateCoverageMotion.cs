using System;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>离散壳型、洋龄和归属的采样步。小转角累积到可跨格的尺度后一次消费，反向转动可抵消。</summary>
internal sealed class PlateCoverageMotion
{
	internal PlateCoverageState Next { get; }
	internal RotationD[] InverseSteps { get; }

	internal PlateCoverageMotion(Ball ball, PlateMovementResult movement)
	{
		var state = movement.Source.ModuleStates.Find<PlateCoverageState>();
		var pending = new RotationD[movement.Plates.Count];
		InverseSteps = new RotationD[pending.Length];
		double spacing = SpatialScale.Of(ball).NeighborCenterKm / SphericalFbmNoise.WorldRadiusKm;
		for (int id = 0; id < pending.Length; id++)
		{
			pending[id] = RotationD.Identity;
			if (movement.Plates[id].IsExtinct) continue;
			var prior = state != null && id < state.PendingInverse.Count ? state.PendingInverse[id] : RotationD.Identity;
			var step = movement.InverseSurfaceMoves[id];
			// 可直接解析的运动仍按本轮局部形变采样。
			if (ReferenceEquals(prior, RotationD.Identity) && CrossesCell(step)) continue;
			var accumulated = RotationOps.Compose(prior, step);
			if (CrossesCell(accumulated)) InverseSteps[id] = accumulated;
			else
			{
				pending[id] = accumulated;
				InverseSteps[id] = RotationD.Identity;
			}
		}
		Next = new PlateCoverageState(pending);

		// 单位四元数的向量模乘二是最大单位球弦长。
		bool CrossesCell(RotationD turn)
			=> 4 * (turn.X * turn.X + turn.Y * turn.Y + turn.Z * turn.Z) >= spacing * spacing;
	}
}
