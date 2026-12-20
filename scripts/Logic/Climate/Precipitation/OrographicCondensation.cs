using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using World.H3Grid;
using World.Utils;

namespace World.Logic;

/// <summary>按月追溯低空风的上游地形，估计同一水汽输送范围内各格相对成雨倾向。</summary>
internal sealed class OrographicCondensation
{
	const float FetchKm = 370;
	readonly Ball _ball;
	readonly float[] _elevation;
	readonly int[] _land;
	readonly int _steps;
	readonly float _gain;

	internal OrographicCondensation(Ball ball, float[] height, float sea, float orographicGain)
	{
		_ball = ball;
		_gain = Math.Clamp(2 * orographicGain, 0, 2);
		_land = Enumerable.Range(0, height.Length).Where(i => height[i] > sea).ToArray();
		_elevation = Array.ConvertAll(height, h => Math.Max(0, h - sea));
		float spacing = (float)SpatialScale.Of(ball).NeighborCenterKm;
		_steps = Math.Clamp((int)Math.Round(FetchKm / spacing), 1, 12);
		// 用山坡的平均高度，避免狭窄河床在山体内产生逐格交替的雨影。
		if (spacing < 120) FieldBlurOps.Blur(ball, _elevation, 0.7f, 2);
		for (int i = 0; i < height.Length; i++)
			_elevation[i] = height[i] > sea ? 0.7f * _elevation[i] + 0.3f * (height[i] - sea) : 0;
	}

	internal float[][] Build(WindSet lowWind, float[][] rain, CancellationToken cancellation)
	{
		var weights = new float[rain.Length][];
		var options = new ParallelOptions { CancellationToken = cancellation,
			MaxDegreeOfParallelism = Math.Min(4, System.Environment.ProcessorCount) };
		Parallel.For(0, rain.Length, options, m =>
			weights[m] = BuildMonth(lowWind.Monthly[m], rain[m], cancellation));
		return weights;
	}

	readonly record struct Inflow(int Left, int Right, float Fraction)
	{
		internal float Sample(float[] field) => field[Left] + Fraction * (field[Right] - field[Left]);
	}

	// 取与来风最一致的两个邻格插值，避免风向略变时整条山脉的雨影跳到另一列。
	Inflow FromUpwind(int cell, Vector3 wind)
	{
		var dirs = _ball.CellDirs;
		int first = cell, second = cell;
		float a = 0, b = 0;
		foreach (int neighbor in _ball.CellNeighbors[cell])
		{
			float alignment = (dirs[cell] - dirs[neighbor]).Normalized().Dot(wind);
			if (alignment > a) { (a, b) = (alignment, a); (first, second) = (neighbor, first); }
			else if (alignment > b) { b = alignment; second = neighbor; }
		}
		float mix = a > 0 ? Math.Clamp(b / a - 0.5f, 0, 0.5f) : 0;
		return new(first, second, mix);
	}

	internal float[] BuildMonth(Vector3[] wind, float[] rain, CancellationToken cancellation)
	{
		int n = _elevation.Length;
		var inflow = new Inflow[n];
		var source = new float[n];
		var barrier = new float[n];
		var nextSource = new float[n];
		var nextBarrier = new float[n];
		var weights = new float[n];
		Array.Fill(weights, 1f);
		for (int i = 0; i < n; i++)
			if (_elevation[i] == 0) source[i] = nextSource[i] = 1;
		foreach (int i in _land) inflow[i] = FromUpwind(i, wind[i]);

		// 从海洋向下风传播水汽可达性。上风山脊的遮挡沿途衰减，迎风抬升取近处高度差。
		float decay = MathF.Exp(-1f / _steps);
		for (int step = 0; step < _steps; step++)
		{
			cancellation.ThrowIfCancellationRequested();
			foreach (int i in _land)
			{
				var up = inflow[i];
				nextSource[i] = decay * up.Sample(source);
				float rise = up.Sample(_elevation) - _elevation[i];
				nextBarrier[i] = Math.Max(0, rise + decay * up.Sample(barrier));
			}
			(source, nextSource) = (nextSource, source);
			(barrier, nextBarrier) = (nextBarrier, barrier);
		}
		foreach (int i in _land)
		{
			float speed = Math.Min(1, wind[i].Length() * 4);
			float climb = Math.Max(0, _elevation[i] - inflow[i].Sample(_elevation));
			float lift = MathF.Tanh(climb / 190);
			float shadow = MathF.Tanh(barrier[i] / 620);
			float exposure = _gain * (0.9f * lift - 1.35f * shadow) + 0.48f * source[i];
			float tendency = Math.Clamp(MathF.Sqrt(rain[i] / 75), 0.38f, 1.65f);
			weights[i] = Math.Clamp(tendency * MathF.Exp(speed * exposure), 0.18f, 3.4f);
		}
		return weights;
	}
}
