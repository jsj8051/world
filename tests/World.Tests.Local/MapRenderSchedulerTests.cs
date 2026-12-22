using System;
using System.Collections.Generic;
using Godot;
using World.Render;
using World.Utils;

namespace World.Tests;

internal static class MapRenderSchedulerTests
{
	sealed class Mode(string name) : MapMode(new MapModeLayers(MapSurfaceLayer.Terrain))
	{
		public override string Name => name;
		public override Color CellColorAt(int i) => default;
	}

	sealed class Target : IMapRenderTarget
	{
		public MapMode Current { get; private set; }
		internal readonly List<MapMode> Started = new();
		internal bool SurfaceReady = true;
		internal bool LayersReady = true;
		internal bool FailSurface;
		internal int Cancellations, LayerSteps, WarmUps;
		internal MapMode Reused;
		internal Action Committed;

		public void CancelPreparation() => Cancellations++;

		public void PrepareSurface(MapMode mode, MapMode reusable)
		{
			Started.Add(mode);
			Reused = reusable;
		}

		public bool TryCommitSurface(MapMode mode, TimeBudget budget)
		{
			if (FailSurface) throw new InvalidOperationException("surface");
			if (!SurfaceReady) return false;
			Current = mode;
			Committed?.Invoke();
			return true;
		}

		public bool AdvanceLayers(TimeBudget budget, double delta)
		{
			LayerSteps++;
			return LayersReady;
		}

		public void WarmUpChunks(TimeBudget budget) => WarmUps++;
	}

	static bool Tick(MapRenderScheduler scheduler)
		=> scheduler.Advance(new TimeBudget(1000), 0.016, allowWarmUp: true);

	internal static void LatestRequestWins()
	{
		var target = new Target();
		var scheduler = new MapRenderScheduler(target);
		var terrain = new Mode("地形");
		var wind = new Mode("七月风场");
		scheduler.Request(terrain);
		Program.True(Tick(scheduler) && target.WarmUps == 0, "首屏交付前不能预加载格面");
		scheduler.Request(new Mode("海拔"));
		scheduler.Request(new Mode("地面风"));
		scheduler.Request(wind);
		Program.True(scheduler.Status == new MapRenderStatus(wind, terrain, MapRenderStage.Queued) &&
			!scheduler.Advance(new TimeBudget(0)) && target.Started.Count == 1, "输入或零预算查询启动了中间任务");
		target.SurfaceReady = false;
		Program.True(!Tick(scheduler) && !Tick(scheduler) && target.Started.Count == 2 &&
			target.Started[1] == wind && target.Reused == terrain && target.LayerSteps == 1 &&
			scheduler.Status == new MapRenderStatus(wind, terrain, MapRenderStage.PreparingSurface),
			"只应启动最后一份请求，底图未齐时仍读取地形");
		target.SurfaceReady = true;
		target.LayersReady = false;
		Program.True(!Tick(scheduler) && target.WarmUps == 0 &&
			scheduler.Status == new MapRenderStatus(wind, wind, MapRenderStage.PreparingLayers),
			"提交底图后应切换拾取并继续等待图层");
		target.LayersReady = true;
		Program.True(Tick(scheduler) && scheduler.Status.Stage == MapRenderStage.Ready &&
			target.WarmUps == 0, "图层就绪当轮不应追加预加载");
		int notifications = 0;
		scheduler.StatusChanged += () => notifications++;
		int layers = target.LayerSteps;
		Program.True(scheduler.Advance(new TimeBudget(0)) && target.LayerSteps == layers &&
			Tick(scheduler) && target.WarmUps == 1 && notifications == 0, "零预算应只读，空闲推进不重复通知");
	}

	internal static void ReplaceAndStop()
	{
		var target = new Target { SurfaceReady = false };
		var scheduler = new MapRenderScheduler(target);
		scheduler.Request(new Mode("旧任务"));
		Tick(scheduler);
		int before = target.Cancellations;
		var next = new Mode("新任务");
		scheduler.Request(next);
		target.SurfaceReady = true;
		target.LayersReady = false;
		Program.True(!Tick(scheduler) && target.Cancellations == before + 1 && target.Current == next,
			"新任务启动前必须撤销旧底图");
		target.LayersReady = true;
		scheduler.Request(new Mode("重烘"), forceRebake: true);
		Program.True(Tick(scheduler) && target.Cancellations == before + 2 && target.Reused == null,
			"重烘必须撤销旧图层并跳过颜色复用");
		target.SurfaceReady = false;
		scheduler.Request(new Mode("将取消"));
		Tick(scheduler);
		before = target.Cancellations;
		int starts = target.Started.Count;
		scheduler.Stop();
		scheduler.Stop();
		scheduler.Request(next);
		Program.True(!Tick(scheduler) && target.Cancellations == before + 1 && target.Started.Count == starts &&
			scheduler.Status.Stage == MapRenderStage.Stopped, "关闭后不得重新调度或重复撤销");
	}

	internal static void RecoverAndReselect()
	{
		var target = new Target();
		var scheduler = new MapRenderScheduler(target);
		var original = new Mode("原图");
		scheduler.Request(original);
		Tick(scheduler);
		target.FailSurface = true;
		var failed = new Mode("故障图");
		scheduler.Request(failed);
		Program.Throws(() => Tick(scheduler), "应向装配调用者报告准备异常");
		Program.True(!Tick(scheduler) &&
			scheduler.Status == new MapRenderStatus(failed, original, MapRenderStage.Failed),
			"底图失败后应保留已显示的模式，不能自行重复提交");
		target.FailSurface = false;
		var newer = new Mode("更新选择");
		target.Committed = () => scheduler.Request(newer);
		scheduler.Request(new Mode("恢复"));
		Program.True(!Tick(scheduler) && scheduler.Status.Stage == MapRenderStage.Queued &&
			scheduler.Status.Requested == newer, "提交回调中的改选被旧任务的完成通知覆盖");
		target.Committed = null;
		Program.True(Tick(scheduler) && target.Current == newer, "新请求应可恢复显示");
	}
}
