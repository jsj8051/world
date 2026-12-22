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
using Vector3 = Godot.Vector3;

namespace World.Tests;

internal static class RenderPreparationTests
{
	sealed class Source : IWorldFactsSource
	{
		public WorldFacts Facts { get; set; }
	}

	static WorldFacts Generate() => StaticWorldGenerator.Generate(new Ball(1, 2f), new WorldSpec()).Facts;

	internal static void MapLegends()
	{
		var source = new Source { Facts = Generate() };
		foreach (var mode in WorldGenMapModes.CreateAll(source))
		for (int variant = 0; variant < (mode.VariantOptions?.Count ?? 1); variant++)
		for (int parameter = 0; parameter < (mode.ParameterOptions?.Count ?? 1); parameter++)
		{
			mode.SetVariant(variant);
			mode.SetParameter(parameter);
			foreach (var level in Enum.GetValues<MapZoomLevel>())
			{
				var legend = mode.LegendAt(level);
				Program.True(!string.IsNullOrWhiteSpace(legend?.Summary), $"{mode.Name} {level} 缺少读图提示");
				var symbols = (SymbolLegend)legend;
				Program.True(symbols.Keys.Count > 0, $"{mode.Name} 缺少图例符号");
				if (mode is EnvironmentLevelMode)
					Program.True(symbols.Keys.Count == (mode is ElevationMode ? 6 : 7), "图例需覆盖所有等级");
				Program.True(mode.VariantIndex == variant && mode.ParameterIndex == parameter,
					"读取图例不得修改模式选项");
			}
		}
	}

	internal static void WindCellColorReuse()
	{
		var facts = Generate();
		var source = new Source { Facts = facts };
		var wind = new WindMode(source);
		var displayed = wind.Capture(facts);
		var initial = MapTextureData.CellColors(displayed, facts.Ball.CellIds.Length, default);
		for (int variant = 0; variant < wind.VariantOptions.Count; variant++)
		for (int month = 0; month < wind.ParameterOptions.Count; month++)
		{
			wind.SetVariant(variant);
			wind.SetParameter(month);
			var next = wind.Capture(facts);
			Program.True(next.CanReuseCellColorsFrom(displayed) &&
				MapTextureData.CellColors(next, facts.Ball.CellIds.Length, default).Pixels.SequenceEqual(initial.Pixels),
				"风场底色应与月份和风层无关");
		}
		var other = new TemperatureMode(source).Capture(facts);
		Program.True(!wind.Capture(Generate()).CanReuseCellColorsFrom(displayed) &&
			!displayed.CanReuseCellColorsFrom(other) && !other.CanReuseCellColorsFrom(displayed) &&
			!displayed.CanReuseCellColorsFrom(null), "不能复用其他快照、其他模式或尚未显示的底图");
	}

	internal static void FrozenCellColors()
	{
		var facts = Generate();
		var source = new Source { Facts = facts };
		foreach (var mode in WorldGenMapModes.CreateAll(source).Where(mode => mode is not TerrainMode && mode.Layers.SurfaceRule is not ScalarSurfaceRule))
		for (int variant = 0; variant < (mode.VariantOptions?.Count ?? 1); variant++)
		for (int parameter = 0; parameter < (mode.ParameterOptions?.Count ?? 1); parameter++)
		{
			mode.SetVariant(variant);
			mode.SetParameter(parameter);
			var frozen = mode.Capture(facts);
			mode.SetVariant(0);
			mode.SetParameter(0);
			source.Facts = null;
			var surface = MapSurfaceData.Prepare(frozen, false, default);
			Program.True(frozen.ParameterIndex == parameter && frozen.VariantIndex == variant, "参数被后续请求修改");
			source.Facts = facts;
			mode.SetVariant(variant);
			mode.SetParameter(parameter);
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

	internal static void ElevationField() => CheckLevels(new ElevationMode(new Source { Facts = Generate() }));
	internal static void PrecipitationField() => CheckLevels(new PrecipitationMode(new Source { Facts = Generate() }));
	internal static void TemperatureField() => CheckLevels(new TemperatureMode(new Source { Facts = Generate() }));

	static void CheckLevels(EnvironmentLevelMode mode)
	{
		var facts = mode.Facts;
		var field = (ScalarSurfaceRule)mode.Layers.SurfaceRule;
		for (int month = 0; month <= (mode is ElevationMode ? 0 : 12); month++)
		{
			mode.SetParameter(month);
			var frozen = mode.Capture(facts);
			mode.SetParameter(0);
			var texture = MapSurfaceData.Prepare(frozen, false, default).Texture;
			var channels = MemoryMarshal.Cast<byte, float>(texture.Pixels);
			int stride = mode is ElevationMode ? 1 : 2;
			Program.True(channels.Length == texture.Width * texture.Height * stride, "专题图通道数错误");
			for (int i = 0; i < facts.EnvironmentByCell.Count; i++)
			{
				var c = facts.EnvironmentByCell[i];
				bool north = facts.Ball.CellDirs[i].Y >= 0;
				int expected = mode switch
				{
					ElevationMode => (int)c.Elevation,
					TemperatureMode => (int)facts.Rules.TemperatureAt(c, month, north),
					_ => (int)facts.Rules.RainfallAt(c, month, north)
				};
				if (stride == 2)
					Program.True(channels[2 * i + 1] == (facts.FinalLand[i] ? 1f : 0f), "气候纹理海陆通道错误");
				Program.True(channels[stride * i] == expected && frozen.CellColorAt(i) == field.Scale.ColorAt(expected, facts.FinalLand[i]),
					"等级、色带和底图取色必须一致");
			}
		}
	}

	internal static void WindField()
	{
		var facts = Generate();
		var mode = new WindMode(new Source { Facts = facts });
		var land = mode.CellColorAt(facts.FinalLand.AsSpan().IndexOf(true));
		var sea = mode.CellColorAt(facts.FinalLand.AsSpan().IndexOf(false));
		Program.True(land.R > sea.R && land.G > sea.G && land.B > sea.B, "风场应使用浅色陆地和深色海洋");
		var kinds = new[] { WindKind.Surface, WindKind.Low, WindKind.Free };
		for (int k = 0; k < kinds.Length; k++)
		for (int month = 0; month <= facts.Wind.MonthCount; month++)
		{
			mode.SetVariant(k);
			mode.SetParameter(month);
			var frozen = (WindMode)mode.Capture(facts);
			Program.True(frozen.SelectedKind == kinds[k] && frozen.SelectedMonth == month, "风层或月份错误");
			for (int i = 0; i < facts.FinalLand.Length; i++)
				Program.True(frozen.CellColorAt(i) == (facts.FinalLand[i] ? land : sea), "风速不应改变底图颜色");
			foreach (var zoom in Enum.GetValues<MapZoomLevel>())
				Program.True(frozen.Shows(MapOverlay.Wind, zoom) && !frozen.Shows(MapOverlay.Rivers, zoom) &&
					!frozen.Shows(MapOverlay.CellBorders, zoom), "风场三档均显示风丝，隐藏河网和格界");
		}
		var density = ((FlowLayerRule)mode.Layers.RuleFor(MapOverlay.Wind)).Density;
		float transition = density.Sample(new MapZoomBlend(0, 0.5f, 0.5f));
		Program.True(0 < density.Far && density.Far < density.Medium && density.Medium < transition &&
			transition < density.Near && density.Near == 1, "风丝随视距拉近连续加密");
		Program.True(WindLineBuilder.DensityAt(0) == 0 && WindLineBuilder.DensityAt(1) == 1 &&
			WindLineBuilder.DensityAt(-1) == 0 && WindLineBuilder.DensityAt(2) == 1, "风丝密度应限制在 0 到 1");
		for (int i = 1; i <= 100; i++)
			Program.True(WindLineBuilder.DensityAt(i / 100f) > WindLineBuilder.DensityAt((i - 1) / 100f),
				"风速增大时风丝保留比例应提高");
	}

	internal static void OceanCurrents()
	{
		var facts = Generate();
		var source = new Source { Facts = facts };
		var currents = new OceanCurrentMode(source);
		var wind = new WindMode(source);
		Program.True(currents.CanReuseCellColorsFrom(wind) && wind.CanReuseCellColorsFrom(currents) &&
			!currents.CanReuseCellColorsFrom(wind.Capture(Generate())), "风场与洋流仅在同一快照共用海陆纹理");
		for (int i = 0; i < facts.FinalLand.Length; i++)
			Program.True(wind.CellColorAt(i) == currents.CellColorAt(i), "切换流场不能改变海陆底色");
		var rule = (FlowLayerRule)currents.Layers.RuleFor(MapOverlay.OceanCurrent);
		var arc = rule.MinimumArcRadians;
		var density = rule.Density;
		Program.True(arc.Far > arc.Medium && arc.Medium > arc.Near && arc.Near == 0 &&
			density.Far > 0 && density.Far < density.Medium && density.Medium < density.Near && density.Near == 1,
			"拉近时要增加流线并逐步显示较短的路径");
		var warm = CurrentLineBuilder.StyleAt(1, 1);
		var cold = CurrentLineBuilder.StyleAt(-1, 1);
		var weak = CurrentLineBuilder.StyleAt(1, 0.25f);
		Program.True(warm.Color.R > warm.Color.B && cold.Color.B > cold.Color.R &&
			warm.Density == cold.Density && warm.Color == weak.Color, "冷暖只决定色相，不能改变相同强度的密度");
		Program.True(CurrentLineBuilder.StyleAt(0, 0).Density == 0 && weak.Density > 0 &&
			weak.Density < warm.Density && warm.Density == 1, "静水处隐藏流线，强流比弱流密集");
	}

	internal static void TerrainPixels()
	{
		var facts = Generate();
		var mode = new TerrainMode(new Source { Facts = facts });
		var first = MapSurfaceData.Prepare(mode, true, default);
		var next = MapSurfaceData.Prepare(mode, false, default);
		Program.True(first.TerrainParts.Length == 1 && next.TerrainParts == null &&
			first.Texture.Pixels.SequenceEqual(next.Texture.Pixels), "重烘时不应重建地形网格");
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

	internal static void RiverStylesTrackMonthlyFlow()
	{
		var facts = MapSamples.Generate(2, new WorldSpec { Seed = 42 }).Facts;
		var grades = RiverDisplayHierarchy.Build(facts);
		var anchors = Enumerable.Range(0, grades.Length).Reverse()
			.Where(cell => grades[cell] >= 0)
			.Select(cell => new RiverStyleAnchor(cell, grades[cell])).ToArray();
		Program.True(anchors.Length > 0 && facts.Rivers.SeasonalRunoffKm3.Length == grades.Length, "样本应有逐月河流数据");
		var styles = new RiverStyleTable(facts, anchors);
		var annual = styles.PrepareMonth(0, default);
		for (int month = 0; month <= 12; month++)
		{
			var data = styles.PrepareMonth(month, default);
			var values = MemoryMarshal.Cast<byte, float>(data.Pixels);
			for (int i = 0; i < anchors.Length; i++)
			{
				var anchor = anchors[i];
				double flow = facts.Rivers.DischargeM3s(anchor.Cell, month);
				Program.True(values[4 * i + 3] == RiverDisplayHierarchy.Width(anchor.Grade, flow),
					"河道锚点线宽应使用对应格的当月流量");
			}
		}
		Program.True(annual.Pixels.SequenceEqual(styles.PrepareMonth(0, default).Pixels), "逐月查询后全年河道样式应保持一致");

		var geometry = RiverLineGeometry.Build(facts, default);
		var july = geometry.Styles.PrepareMonth(7, default);
		var pixels = MemoryMarshal.Cast<byte, float>(july.Pixels);
		foreach (var surface in geometry.Surfaces)
		foreach (var uv in surface.Parameters)
		{
			int start = (int)uv.X;
			int end = uv.Y == 0 ? start : start + 1;
			Program.True(uv.X == start && start >= 0 && uv.Y is >= 0f and <= 1f &&
				end < pixels.Length / 4 && pixels[4 * start] > 0 && pixels[4 * end] > 0,
				"样条两端必须指向实际锚点，不能读到纹理行尾的空白像素");
		}
	}

	internal static void ChunkStream()
	{
		var ball = new Ball(1, 2f);
		using var stream = new CellMeshStream(ball);
		var parents = H3.GetRes0Cells();
		var (width, height) = MapTextureData.CellSize(ball.CellIds.Length);
		int count = 0;
		void CheckChunk(CellMeshChunk part)
		{
			Program.True(part.Parent == parents[count++], "专题图分块顺序错误");
			CheckGeometry(part.High, ball.Res);
			CheckGeometry(part.Low, ball.Res - 1);

			void CheckGeometry(CellMeshGeometry actual, int level)
			{
				var expected = CellMeshGeometry.Build(ball, part.Parent, level, width, height);
				Program.True(actual.Bounds == expected.Bounds && actual.Positions.SequenceEqual(expected.Positions)
					&& actual.Uvs.SequenceEqual(expected.Uvs) && actual.Indices.SequenceEqual(expected.Indices),
					"分块复用缓冲区后与独立生成的网格不一致");
			}
		}
		Program.True(SpinWait.SpinUntil(() =>
		{
			while (stream.TryConsume(CheckChunk)) { }
			return count == stream.Count;
		}, TimeSpan.FromSeconds(10)) && count == parents.Length, "未收到全部基格");
	}

	internal static void HorizonRetainsVisibleCells()
	{
		var ball = new Ball(2, 2f);
		foreach (int level in new[] { 0, 1, 2 })
		{
			var meshes = H3.GetRes0Cells().Select(id => CellMeshGeometry.Build(ball, id, level, 80, 80)).ToArray();
			float ratio = meshes.Min(mesh => mesh.Bounds.InnerRadiusRatio);
			foreach (var mesh in meshes)
			{
				var bounds = mesh.Bounds;
				float minDot = MathF.Cos(bounds.AngularRadius);
				Program.True(mesh.Positions.All(p => p.Normalized().Dot(bounds.Axis) >= minDot - 1e-6f),
					"分块方向范围漏掉顶点");
				for (int i = 0; i < mesh.Indices.Length; i += 3)
				{
					var center = mesh.Positions[mesh.Indices[i]].Normalized();
					for (int j = 0; j < 3; j++)
						Program.True(center.Dot(mesh.Positions[mesh.Indices[i + j]]) >= ratio * ball.Radius - 1e-6f,
							"内球可能穿出格面");
				}
			}

			foreach (float distance in new[] { 1.02f, 1.7f, 5f })
			foreach (var direction in new[] { Vector3.Up, Vector3.Left, new Vector3(1, -2, 3).Normalized() })
			{
				var eye = direction * (distance * ball.Radius);
				var horizon = SphereHorizon.FromEye(eye, ball.Radius, ratio, 1f);
				var hidden = meshes.Where(mesh => !horizon.Intersects(mesh.Bounds.Axis, mesh.Bounds.AngularRadius)).ToArray();
				Program.True(hidden.Length > 0 && hidden.Length < meshes.Length, "未正确区分球面前后两侧");
				foreach (var mesh in hidden)
				foreach (var vertex in mesh.Positions)
				{
					var ray = vertex - eye;
					float t = -eye.Dot(ray) / ray.LengthSquared();
					Program.True(t > 0f && t < 1f && (eye + ray * t).Length() <= ratio * ball.Radius + 1e-5f,
						"被剔除的顶点可从球外直接看到");
				}
			}
			Program.True(SphereHorizon.FromEye(Vector3.Zero, ball.Radius, ratio, 1f).Intersects(Vector3.Back, 0f),
				"球内观察时应停用遮挡剔除");
		}
	}

	internal static void RepeatableFlows()
	{
		var facts = Generate();
		Check(() => new FlowWorkspace().Build(new WindLineBuilder(facts, 6, WindKind.Low, default)));
		Check(() => new FlowWorkspace().Build(new CurrentLineBuilder(facts, default)));

		static void Check(Func<FlowMeshPlan> build)
		{
			var a = build();
			var b = build();
			Program.True(a.Count > 0 && a.Count == b.Count && a.MaxPoints == b.MaxPoints &&
				a.Instances.SequenceEqual(b.Instances), "相同流场的实例、分页或动画相位不一致");
			FlowMeshBuffer next = null;
			long bytes = a.MaxPoints * 2L * 12 + a.Instances.LongLength * sizeof(float);
			for (int i = 0; i < a.Count; i++)
			{
				var first = a.PrepareBatch(i, null, default);
				next = b.PrepareBatch(i, next, default);
				Program.True(first.Pixels.Length == a.Width * a.Height * 16 && first.Pixels.SequenceEqual(next.Pixels),
					"相同的流场生成了不同的几何或动画参数");
				bytes += first.Pixels.Length;
			}
			Program.True(a.PayloadBytes == bytes && b.PayloadBytes == bytes, "缓存应计入纹理、模板与实例");
		}
	}

	internal static void DiscardLateResource()
	{
		var timeout = TimeSpan.FromSeconds(5);
		using var started = new ManualResetEventSlim();
		using var finish = new ManualResetEventSlim();
		using var released = new ManualResetEventSlim();
		var retired = new object();
		var current = new object();
		int discardCount = 0;
		using var work = new LatestTask<object>(item =>
		{
			Interlocked.Increment(ref discardCount);
			if (ReferenceEquals(item, retired)) released.Set();
		});
		work.Start(_ =>
		{
			started.Set();
			finish.Wait(timeout);
			return retired;
		});
		Program.True(started.Wait(timeout), "旧资源加载未开始");
		work.Start(_ => current);
		finish.Set();
		Program.True(released.Wait(timeout), "被替换的请求仍持有迟到的资源");
		object result = null;
		Program.True(SpinWait.SpinUntil(() => work.TryTake(out result), timeout) && ReferenceEquals(result, current),
			"新资源没有交付给调用方");
		work.Cancel();
		work.Dispose();
		Program.True(discardCount == 1, "取消或释放时重复回收了已移交的资源");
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
