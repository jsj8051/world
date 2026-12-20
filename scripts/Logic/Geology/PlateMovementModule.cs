using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>从旋转驱动生成本轮姿态；生产入口先求大陆接触响应，同时输出材料的局部变形运动。</summary>
public sealed class PlateMovementModule : IWorldSculptingModule<WorldSculptingState, WorldSculptingModuleOutput>
{
	public const string ModuleId = "plate.movement";
	public const string PosesFact = "plate.poses";
	readonly PlateRotation[] _rotations;
	readonly PlateMotionSolver _response;
	readonly PlateDrivingField _driving;

	public string Id => ModuleId;
	public IReadOnlyCollection<string> Dependencies { get; } = Array.Empty<string>();
	public IReadOnlyCollection<string> RequiredFacts { get; } = Array.Empty<string>();
	public IReadOnlyCollection<string> ProducedFacts { get; } = Array.AsReadOnly(new[] { PosesFact });

	/// <summary>冻结逐板块每轮旋转计划；必须覆盖整个板块表，静止板块须显式提供零角度指令。</summary>
	/// <example><code>var module = new PlateMovementModule(rotations);</code></example>
	public PlateMovementModule(IEnumerable<PlateRotation> rotations)
	{
		if (rotations == null) throw new ArgumentNullException(nameof(rotations));
		_rotations = rotations.ToArray();
		if (_rotations.Length == 0) throw new ArgumentException("旋转计划不能为空", nameof(rotations));
		for (int i = 0; i < _rotations.Length; i++)
			if (_rotations[i] == null || _rotations[i].PlateId != i)
				throw new ArgumentException($"旋转计划必须按板块 ID 连续排列：{i}", nameof(rotations));
	}

	/// <summary>生产运动用旋转计划初始化，后续继承上轮接触响应或分合后的运动。</summary>
	internal PlateMovementModule(IEnumerable<PlateRotation> rotations, Ball ball, EvolutionSpec material,
		SculptingSurfaceState mantleReference = null) : this(rotations)
	{
		var frozen = new EvolutionSpec(); material.CopyTo(frozen);
		_response = new PlateMotionSolver(ball, frozen);
		if (mantleReference != null) _driving = new PlateDrivingField(ball, mantleReference, _rotations, frozen);
	}

	/// <summary>从来源姿态计算本轮新姿态；旋转按世界坐标左乘，不读取旧物理 Omega。</summary>
	public void Execute(WorldSculptingRoundData<WorldSculptingState, WorldSculptingModuleOutput> data,
		CancellationToken cancellation)
	{
		long profile = WorldBuildProfile.Start();
		var source = data.Source;
		if (_rotations.Length > source.Plates.Count) throw new ArgumentException("旋转计划与世界板块数不一致");
		var plates = new SculptingPlateState[source.Plates.Count];
		var rotations = new PlateRotation[plates.Length];
		for (int i = 0; i < rotations.Length; i++)
			rotations[i] = source.Plates[i].RotationOverride ?? (i < _rotations.Length ? _rotations[i]
				: throw new ArgumentException($"板块 {i} 缺少旋转计划"));
		// 接触解给出受阻后的实际运动。自动驱动从自身的上轮值演化，避免反复衰减同一份驱动力。
		PlateRotation[] driving = null;
		if (_driving != null)
		{
			for (int i = 0; i < rotations.Length; i++)
				rotations[i] = source.Plates[i].DrivingRotation ?? rotations[i];
			_driving.Apply(source, rotations, cancellation);
			driving = rotations;
		}
		var deformation = _response?.Solve(source, rotations, cancellation);
		if (deformation != null) rotations = deformation.MeanRotations.ToArray();
		for (int i = 0; i < plates.Length; i++)
		{
			cancellation.ThrowIfCancellationRequested();
			SculptingPlateState plate = source.Plates[i];
			PlateRotation move = rotations[i];
			RotationD orientation = plate.IsExtinct || move.AngleRadians == 0 ? plate.Orientation
				: RotationOps.Compose(RotationOps.FromAxisAngle(move.Axis, move.AngleRadians), plate.Orientation);
			// 仅持久化整板平均转角。局部形变由下一轮的材料、接触和载荷重新求解。
			plates[i] = (deformation == null && _driving == null) || plate.IsExtinct ? plate.WithOrientation(orientation)
				: plate.WithResolvedMotion(orientation, move, driving?[i]);
		}
		cancellation.ThrowIfCancellationRequested();
		data.Write(new PlateMovementResult(source, data.Round, plates, rotations, deformation));
		WorldBuildProfile.Mark(ref profile, "sculpting plate poses");
	}
}
