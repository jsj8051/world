using System;
using System.Threading;
using World.Data;
using World.Data.Work;
using World.H3Grid;

namespace World.Logic;

/// <summary>同一球面世界的重算会话。只有最后请求的成功结果能同时替换地图与阶段缓存。</summary>
public sealed class GeographySession(Ball grid)
{
	readonly Ball _grid = grid ?? throw new ArgumentNullException(nameof(grid));
	readonly object _gate = new();
	readonly Guid _worldId = Guid.NewGuid();
	long _latest;
	GeographyCache _cache;
	WorldFacts _current;

	public WorldFacts Current { get { lock (_gate) return _current; } }

	public WorldFacts Generate(WorldSpec spec, StaticTerrainStyle style = StaticTerrainStyle.Regional,
		CancellationToken cancellation = default, Action<WorkSignal> report = null)
	{
		long ticket;
		GeographyCache previous;
		lock (_gate)
		{
			ticket = ++_latest;
			previous = _cache;
		}
		cancellation.ThrowIfCancellationRequested();
		var flow = new GeographyFlow(_grid, new WorldGenerationPlan(spec, style), cancellation);
		var (facts, cache) = flow.Run(GeographyFlow.World, previous, true, report, worldId: _worldId);
		lock (_gate)
		{
			cancellation.ThrowIfCancellationRequested();
			if (ticket != _latest) throw new OperationCanceledException("已有更新的地理请求，本次结果过期");
			_cache = cache;
			return _current = facts;
		}
	}

	/// <summary>释放阶段保留项并使在途请求过期。已发布事实保持可读。</summary>
	public void ReleaseStages()
	{
		lock (_gate)
		{
			_latest++;
			_cache = null;
		}
	}
}
