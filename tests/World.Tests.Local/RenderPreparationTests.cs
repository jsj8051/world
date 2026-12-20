using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using World.Data;
using World.H3Grid;
using World.Logic;
using World.Render;
using World.Utils;
using World.Utils.H3;

namespace World.Tests;

internal static class RenderPreparationTests
{
	sealed class Source : IWorldFactsSource
	{
		public WorldFacts Facts { get; set; }
	}

	static WorldFacts Generate() => StaticWorldGenerator.Generate(new Ball(1, 2f), new WorldSpec()).Facts;

	internal static void FrozenCellColors()
	{
		var facts = Generate();
		var source = new Source { Facts = facts };
		foreach (var mode in WorldGenMapModes.CreateAll(source).Where(mode => mode is not TerrainMode))
		for (int variant = 0; variant < (mode.VariantOptions?.Count ?? 1); variant++)
		for (int parameter = 0; parameter < (mode.ParameterOptions?.Count ?? 1); parameter++)
		{
			mode.SetVariant(variant);
			mode.SetParameter(parameter);
			var frozen = mode.Capture(facts);
			mode.SetVariant(0);
			mode.SetParameter(0);
			source.Facts = null;
			var surface = MapSurfaceData.Prepare(facts, frozen, false, default);
			Program.True(frozen.ParameterIndex == parameter && frozen.VariantIndex == variant, "参数被后续请求修改");
			source.Facts = facts;
			mode.SetVariant(variant);
			mode.SetParameter(parameter);
			mode.BeginBake();
			var pixels = surface.Texture.Pixels;
			for (int i = 0; i < facts.Ball.CellIds.Length; i++)
			{
				var color = mode.CellColorAt(i).SrgbToLinear();
				int offset = 4 * i;
				Program.True(pixels[offset] == Math.Round(color.R * 255f) &&
					pixels[offset + 1] == Math.Round(color.G * 255f) &&
					pixels[offset + 2] == Math.Round(color.B * 255f) &&
					pixels[offset + 3] == 255, "专题图纹素与当前模式的颜色不一致");
			}
		}
	}

	internal static void TerrainPixels()
	{
		var facts = Generate();
		var mode = new TerrainMode(new Source { Facts = facts });
		var first = MapSurfaceData.Prepare(facts, mode, true, default);
		var next = MapSurfaceData.Prepare(facts, mode, false, default);
		Program.True(first.TerrainIndices.SequenceEqual(TerrainTopology.Triangulate(facts.Ball)) &&
			next.TerrainIndices == null && first.Texture.Pixels.SequenceEqual(next.Texture.Pixels), "重烘时不应重建地形网格");
		var values = MemoryMarshal.Cast<byte, Half>(first.Texture.Pixels);
		for (int i = 0; i < facts.Ball.CellIds.Length; i++)
		{
			var sample = TerrainSample.Read(facts, i);
			var row = values.Slice(12 * i, 12);
			Program.True(row[0] == (Half)sample.Pigment.R && row[4] == (Half)sample.Height &&
				row[5] == (Half)sample.Shore && row[10] == (Half)sample.RiverInfluence &&
				row[11] == (Half)(sample.Lake ? 1 : 0), "自然地貌纹素与地图格心错位");
		}
	}

	internal static void ChunkStream()
	{
		var ball = new Ball(1, 2f);
		using var stream = new CellMeshStream(ball);
		var parents = H3.GetRes0Cells();
		int count = 0;
		Program.True(SpinWait.SpinUntil(() =>
		{
			while (stream.TryRead(out var part))
			{
				Program.True(part.Parent == parents[count++] && part.High.Indices.Length > part.Low.Indices.Length,
					"分块顺序或细节等级错误");
			}
			return count == stream.Count;
		}, TimeSpan.FromSeconds(10)) && count == parents.Length, "未收到全部基格");
	}

	internal static void RepeatableFlows()
	{
		var facts = Generate();
		Check(() => new WindLineBuilder(facts, 6, WindKind.Low, default).Build());
		Check(() => new CurrentLineBuilder(facts, default).Build());

		static void Check(Func<RibbonMeshData> build)
		{
			var first = build();
			var next = build();
			Program.True(first.Positions.Length > 0 && first.Positions.SequenceEqual(next.Positions) &&
				first.Normals.SequenceEqual(next.Normals) && first.Uvs.SequenceEqual(next.Uvs) &&
				first.Parameters.SequenceEqual(next.Parameters) && first.Colors.SequenceEqual(next.Colors) &&
				first.Indices.SequenceEqual(next.Indices), "相同的流场生成了不同的几何或动画参数");
		}
	}

	internal static void OnlyLatestResult()
	{
		using var work = new LatestTask<int>();
		using var started = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		using var retired = new ManualResetEventSlim();
		var timeout = TimeSpan.FromSeconds(5);
		work.Start(token =>
		{
			started.Set();
			release.Wait(timeout);
			if (token.IsCancellationRequested) retired.Set();
			return 1;
		});
		Program.True(started.Wait(timeout) && !work.TryTake(out _), "未完成的任务不应交付");
		work.Start(_ => 2);
		release.Set();
		Program.True(retired.Wait(timeout), "旧任务没有收到取消信号");
		int result = 0;
		Program.True(SpinWait.SpinUntil(() => work.TryTake(out result), timeout) && result == 2 &&
			!work.TryTake(out _), "过期结果被交付或结果重复交付");
		work.Start(_ => 3);
		work.Cancel();
		Program.True(!work.Pending && !work.TryTake(out _), "取消后仍能读取结果");
		work.Start(_ => throw new InvalidOperationException("后台失败"));
		bool failed = false;
		try { SpinWait.SpinUntil(() => work.TryTake(out _), timeout); }
		catch (InvalidOperationException) { failed = true; }
		Program.True(failed && !work.Pending, "后台异常必须交给请求方且不阻塞后续请求");
		work.Start(_ => 4);
		Program.True(SpinWait.SpinUntil(() => work.TryTake(out result), timeout) && result == 4, "失败后无法重试");
	}
}
