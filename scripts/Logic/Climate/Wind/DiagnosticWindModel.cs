using System;
using System.Threading;
using Godot;
using World.Data;

namespace World.Logic;

/// <summary>
/// 细层诊断风模型：把月气压分解为纬向背景与海陆异常后分别求风。
/// 背景风解析保留信风 / 西风带，异常风直接在细层按局地摩擦—科氏平衡生成，
/// 不经过父格平均，因此不会被粗层求解削弱。此模型没有独立时间步，也没有可调季风增益。
/// </summary>
internal static class DiagnosticWindModel
{
	const double AirDensity = 1.2;

	/// <summary>Immutable direction bases and gradient stencil; owned by one fixed world grid.</summary>
	internal sealed class StaticGeometry(Vector3[] directions, int[][] neighbors, double neighborKm,
		Vector3[] east, Vector3[] north, int[] gradientStart, Vector3[] gradientWeights)
	{
		internal readonly Vector3[] East = east, North = north;
		internal readonly int[] GradientStart = gradientStart;
		internal readonly Vector3[] GradientWeights = gradientWeights;
		internal readonly int[][] GradientIndices = neighbors;
		internal bool Matches(ClimateGrid grid) => ReferenceEquals(directions, grid.Dirs)
			&& ReferenceEquals(GradientIndices, grid.Neighbors) && neighborKm == grid.NeighborKm;
	}

	internal sealed class Geometry
	{
		public readonly Vector3[] East;
		public readonly Vector3[] North;
		public readonly float[] Coriolis;
		public readonly float[] TerrainMobility;
		public readonly int[][] GradientIndices;
		public readonly int[] GradientStart;
		public readonly Vector3[] GradientWeights;

		internal Geometry(Vector3[] east, Vector3[] north, float[] coriolis, float[] terrainMobility,
			int[][] gradientIndices, int[] gradientStart, Vector3[] gradientWeights)
		{
			East = east;
			North = north;
			Coriolis = coriolis;
			TerrainMobility = terrainMobility;
			GradientIndices = gradientIndices;
			GradientStart = gradientStart;
			GradientWeights = gradientWeights;
		}
	}

	internal static StaticGeometry BuildStaticGeometry(Vector3[] directions, int[][] neighbors, double neighborKm,
		CancellationToken cancellation = default)
	{
		int n = directions.Length;
		var east = new Vector3[n];
		var north = new Vector3[n];
		var gradientStart = new int[n + 1];
		for (int i = 0; i < n; i++) gradientStart[i + 1] = checked(gradientStart[i] + neighbors[i].Length);
		var gradientWeights = new Vector3[gradientStart[n]];
		const double potentialPerHpa = 100 / AirDensity;
		for (int i = 0; i < n; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			north[i] = TangentField.NorthTangent(directions[i]);
			east[i] = TangentField.EastTangent(directions[i], north[i]);
			var adjacent = neighbors[i];
			double chordScale = Math.Max(1.0, 0.5 * adjacent.Length * neighborKm * 1000);
			float scale = (float)(potentialPerHpa / chordScale);
			for (int k = 0; k < adjacent.Length; k++)
			{
				var chord = directions[adjacent[k]] - directions[i];
				float length = chord.Length();
				gradientWeights[gradientStart[i] + k] = length < 1e-9f ? Vector3.Zero : chord / length * scale;
			}
		}
		return new(directions, neighbors, neighborKm, east, north, gradientStart, gradientWeights);
	}

	internal static Geometry BuildGeometry(ClimateGrid grid, ClimateSpec spec, StaticGeometry staticGeometry = null)
	{
		if (grid == null) throw new ArgumentNullException(nameof(grid));
		if (spec == null) throw new ArgumentNullException(nameof(spec));
		staticGeometry ??= BuildStaticGeometry(grid.Dirs, grid.Neighbors, grid.NeighborKm);
		if (!staticGeometry.Matches(grid)) throw new ArgumentException("Wind geometry belongs to a different grid.", nameof(staticGeometry));
		var coriolis = new float[grid.Count];
		var terrain = new float[grid.Count];
		double rotationSign = spec.Prograde ? 1 : -1;
		for (int i = 0; i < grid.Count; i++)
		{
			coriolis[i] = (float)(2 * 7.2921e-5 * spec.RotationSpeed * rotationSign * Math.Sin(grid.LatRad(i)));
			float height = Math.Clamp(grid.HeightM[i] / 2500f, 0f, 1f);
			terrain[i] = 1 - 0.45f * height * height * (3 - 2 * height);
		}
		return new Geometry(staticGeometry.East, staticGeometry.North, coriolis, terrain,
			staticGeometry.GradientIndices, staticGeometry.GradientStart, staticGeometry.GradientWeights);
	}

	/// <summary>一次邻居遍历同时算出纬向背景与海陆异常的物理势梯度（m/s²）。</summary>
	internal static void BuildGradients(Geometry geometry, int cellCount, float[] zonalHpa, float[] anomalyHpa,
		Vector3[] zonalGradient, Vector3[] anomalyGradient)
	{
		if (zonalHpa == null || anomalyHpa == null || zonalGradient == null || anomalyGradient == null)
			throw new ArgumentNullException("气压场与梯度缓冲不能为空");
		for (int i = 0; i < cellCount; i++)
		{
			var indices = geometry.GradientIndices[i];
			int start = geometry.GradientStart[i];
			float zonalHere = zonalHpa[i], anomalyHere = anomalyHpa[i];
			float zonalX = 0, zonalY = 0, zonalZ = 0, anomalyX = 0, anomalyY = 0, anomalyZ = 0;
			for (int k = 0; k < indices.Length; k++)
			{
				int neighbor = indices[k];
				var weight = geometry.GradientWeights[start + k];
				float zonalDifference = zonalHpa[neighbor] - zonalHere;
				float anomalyDifference = anomalyHpa[neighbor] - anomalyHere;
				zonalX += zonalDifference * weight.X;
				zonalY += zonalDifference * weight.Y;
				zonalZ += zonalDifference * weight.Z;
				anomalyX += anomalyDifference * weight.X;
				anomalyY += anomalyDifference * weight.Y;
				anomalyZ += anomalyDifference * weight.Z;
			}
			zonalGradient[i] = new Vector3(zonalX, zonalY, zonalZ);
			anomalyGradient[i] = new Vector3(anomalyX, anomalyY, anomalyZ);
		}
	}

	internal static (Vector3[] Surface, Vector3[] Low, Vector3[] Free) Compute(Geometry geometry, ClimateGrid grid,
		ClimateSpec spec, Vector3[] zonalGradient, Vector3[] anomalyGradient, CancellationToken cancellation)
	{
		int n = grid.Count;
		var surface = new Vector3[n];
		var low = new Vector3[n];
		var free = new Vector3[n];
		for (int i = 0; i < n; i++)
		{
			if ((i & 4095) == 0) cancellation.ThrowIfCancellationRequested();
			var east = geometry.East[i];
			var north = geometry.North[i];
			double ze = zonalGradient[i].Dot(east), zn = zonalGradient[i].Dot(north);
			double ae = anomalyGradient[i].Dot(east), an = anomalyGradient[i].Dot(north);
			double f = geometry.Coriolis[i];
			double frictionSea = spec.FrictionSurface;
			double frictionSurface = frictionSea * (grid.Land[i] ? spec.FrictionLandFactor : 1);

			var s = Local(ze, zn, frictionSurface, f);
			var sa = Local(ae, an, frictionSurface, f);
			var l = Local(ze, zn, frictionSea * spec.FrictionLowFactor, f);
			var la = Local(ae, an, frictionSea * spec.FrictionLowFactor, f);
			var fr = Local(ze, zn, frictionSea * spec.FrictionFreeFactor, f);
			var fra = Local(ae, an, frictionSea * spec.FrictionFreeFactor, f);

			surface[i] = Saturate(s.East + sa.East, s.North + sa.North, spec.WindSpeedRefMs,
				geometry.TerrainMobility[i], east, north);
			low[i] = Saturate(l.East + la.East, l.North + la.North, spec.WindSpeedRefMs, 1f, east, north);
			free[i] = Saturate(fr.East + fra.East, fr.North + fra.North, spec.WindSpeedRefMs, 1f, east, north);
		}
		return (surface, low, free);
	}

	readonly record struct WindComponents(double East, double North);

	static WindComponents Local(double eastGradient, double northGradient, double friction, double coriolis)
	{
		double denominator = friction * friction + coriolis * coriolis;
		if (denominator <= 0) return default;
		return new WindComponents(
			-(friction * eastGradient + coriolis * northGradient) / denominator,
			(coriolis * eastGradient - friction * northGradient) / denominator);
	}

	static Vector3 Saturate(double east, double north, float referenceSpeed, float terrain, Vector3 eastAxis, Vector3 northAxis)
	{
		double length = Math.Sqrt(east * east + north * north);
		if (length < 1e-9) return Vector3.Zero;
		double proxy = 1 - Math.Exp(-length / Math.Max(1e-6f, referenceSpeed));
		float scale = (float)(proxy / length * terrain);
		return eastAxis * (float)east * scale + northAxis * (float)north * scale;
	}
}
