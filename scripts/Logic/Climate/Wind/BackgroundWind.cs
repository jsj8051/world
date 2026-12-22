using System;
using Godot;
using World.Utils;

namespace World.Logic;

/// <summary>只依赖球面位置和自转的背景风带，季风和地表摩擦由显示风场另行叠加。</summary>
internal readonly struct BackgroundWind
{
	const float EquatorialSpeed = 0.48f;
	readonly float _latitudeDeg;
	readonly float _spin;
	readonly Vector3 _north;
	internal Vector3 East { get; }

	internal BackgroundWind(Vector3 direction, float latitudeDeg, float spin)
	{
		_latitudeDeg = latitudeDeg;
		_spin = spin;
		_north = TangentField.NorthTangent(direction);
		East = TangentField.EastTangent(direction, _north);
	}

	internal Vector3 AtSeason(float season)
	{
		float relative = _latitudeDeg - season * 10 * (1 - Math.Abs(_latitudeDeg) / 90);
		float lat = Math.Abs(relative);
		float west = MathOps.Smoothstep(23, 39, lat) - MathOps.Smoothstep(53, 70, lat);
		return East * ((1.13f * west - EquatorialSpeed) * _spin)
			+ _north * ((0.55f * west - 0.31f) * Math.Clamp(relative / 9, -1, 1));
	}

	// 判雨时还没有雨季。风带不作季节偏移，弱风按相对强度衰减，强风最多取单位向量。
	internal Vector3 ForRainShadow()
	{
		var wind = AtSeason(0);
		return wind / Math.Max(EquatorialSpeed, wind.Length());
	}
}
