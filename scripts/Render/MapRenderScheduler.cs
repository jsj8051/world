using System;
using World.Utils;

namespace World.Render;

public enum MapRenderStage { Idle, Queued, PreparingSurface, PreparingLayers, Ready, Failed, Stopped }

/// <summary>Requested 为玩家选择的快照，Displayed 只在底图提交后更新。Ready 表示所需图层均已就绪。</summary>
public readonly record struct MapRenderStatus(MapMode Requested, MapMode Displayed, MapRenderStage Stage);

public interface IMapRenderStatusSource
{
	MapRenderStatus Status { get; }
	event Action StatusChanged;
}

/// <summary>场景端独占图形资源。调度器只决定何时启动、提交或撤销准备工作。</summary>
internal interface IMapRenderTarget
{
	MapMode Current { get; }
	void CancelPreparation();
	void PrepareSurface(MapMode mode, MapMode reusable);
	bool TryCommitSurface(MapMode mode, TimeBudget budget);
	bool AdvanceLayers(TimeBudget budget, double delta);
	void WarmUpChunks(TimeBudget budget);
}

/// <summary>每个查看器独立调度。输入只替换排队的快照，下一轮有预算时才启动最新请求。</summary>
internal sealed class MapRenderScheduler(IMapRenderTarget target) : IMapRenderStatusSource
{
	const double WarmUpLimitMs = 2;
	bool _forceRebake;
	bool _warmUpFailed;
	public MapRenderStatus Status { get; private set; }
	public event Action StatusChanged;

	internal void Request(MapMode snapshot, bool forceRebake = false)
	{
		if (Status.Stage == MapRenderStage.Stopped) return;
		ArgumentNullException.ThrowIfNull(snapshot);
		_forceRebake = forceRebake;
		Publish(snapshot, MapRenderStage.Queued);
	}

	internal bool Advance(TimeBudget budget, double delta = 0, bool allowWarmUp = false)
	{
		if (budget.Expired) return Status.Stage == MapRenderStage.Ready;
		if (Status.Stage is MapRenderStage.Idle or MapRenderStage.Stopped or MapRenderStage.Failed) return false;
		var request = Status.Requested;
		bool wasReady = Status.Stage == MapRenderStage.Ready;
		try
		{
			if (!AdvanceSurface(request, budget)) return false;
			bool ready = target.AdvanceLayers(budget, delta);
			if (Status.Requested != request) return false;
			Publish(request, ready ? MapRenderStage.Ready : MapRenderStage.PreparingLayers);
		}
		catch
		{
			if (Status.Requested == request)
			{
				target.CancelPreparation();
				Publish(request, MapRenderStage.Failed);
			}
			throw;
		}

		if (wasReady && allowWarmUp && Status.Stage == MapRenderStage.Ready) WarmUp(budget);
		return Status.Stage == MapRenderStage.Ready;
	}

	bool AdvanceSurface(MapMode request, TimeBudget budget)
	{
		if (Status.Stage == MapRenderStage.Queued)
		{
			target.CancelPreparation();
			target.PrepareSurface(request, _forceRebake ? null : target.Current);
			if (Status.Requested != request) return false;
			Publish(request, MapRenderStage.PreparingSurface);
		}
		if (Status.Stage == MapRenderStage.PreparingSurface)
		{
			if (budget.Expired || !target.TryCommitSurface(request, budget)) return false;
			// 提交事件的订阅者也可能在回调中改选地图。
			if (Status.Requested != request) return false;
			Publish(request, MapRenderStage.PreparingLayers);
		}
		return Status.Requested == request;
	}

	void WarmUp(TimeBudget budget)
	{
		if (_warmUpFailed || budget.Expired) return;
		try { target.WarmUpChunks(budget.LimitRemaining(WarmUpLimitMs)); }
		catch
		{
			// 预加载失败不改变当前地图的就绪状态，也不逐帧重试。
			_warmUpFailed = true;
			throw;
		}
	}

	internal void Stop()
	{
		if (Status.Stage == MapRenderStage.Stopped) return;
		target.CancelPreparation();
		Publish(null, MapRenderStage.Stopped);
	}

	void Publish(MapMode request, MapRenderStage stage)
	{
		var next = new MapRenderStatus(request, target.Current, stage);
		if (next == Status) return;
		Status = next;
		StatusChanged?.Invoke();
	}
}
