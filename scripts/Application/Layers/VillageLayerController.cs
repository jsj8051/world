using System;
using System.Collections.Generic;
using Godot;
using World.Data;
using World.Logic;
using World.Render;

namespace World.Application.Layers;

/// <summary>
/// 根据村庄占用的格号、当前阶段与地图模式的图层声明控制渲染。
/// 位于应用层而非渲染层——阶段（文明演化 / 正式游玩）是会话语义，渲染层只负责"给定数据怎么画"。
/// 只在 <see cref="IsApplicable"/> 成立时创建 <see cref="VillageOverlay"/>，否则立刻释放节点；
/// 数据变化由 <see cref="IMapLayerDataSource{T}"/> 的 Changed 驱动，不持有业务数据副本。
/// </summary>
internal sealed class VillageLayerController : IMapLayer, IMapLayerOpacity, IMapLayerOrder, IDisposable
{
	readonly Node _host;
	readonly IMapLayerDataSource<IReadOnlyCollection<ulong>> _villages;
	readonly IMapLayerDataSource<WorldStage> _stage;
	WorldFacts _facts;
	bool _enabled;
	float _opacity = 1f;
	int _drawOrder;
	public MapOverlay Overlay => MapOverlay.Villages;
	VillageOverlay _overlay;
	bool _disposed;

	internal VillageLayerController(Node host,
		IMapLayerDataSource<IReadOnlyCollection<ulong>> villages,
		IMapLayerDataSource<WorldStage> stage)
	{
		_host = host ?? throw new ArgumentNullException(nameof(host));
		_villages = villages ?? throw new ArgumentNullException(nameof(villages));
		_stage = stage ?? throw new ArgumentNullException(nameof(stage));
		_villages.Changed += Refresh;
		_stage.Changed += Refresh;
	}

	internal static bool IsApplicable(WorldStage stage, bool enabled, int villageCount)
		=> villageCount > 0
			&& stage is WorldStage.CivilizationEvolution or WorldStage.Playing
			&& enabled;

	public void SetContext(WorldFacts facts, MapMode mode, bool enabled)
	{
		if (_disposed) throw new ObjectDisposedException(nameof(VillageLayerController));
		bool factsChanged = !ReferenceEquals(_facts, facts);
		_facts = facts;
		_enabled = enabled;
		SyncOverlay(factsChanged);
	}

	void Refresh() => SyncOverlay(true);

	public void SetDrawOrder(int order)
	{
		_drawOrder = order;
		if (_overlay != null) _overlay.ZIndex = order;
	}

	public void SetOpacity(float opacity)
	{
		_opacity = opacity;
		if (_overlay != null) _overlay.SelfModulate = new Color(1, 1, 1, opacity);
	}

	void SyncOverlay(bool dataChanged)
	{
		if (_disposed) return;
		var villages = _villages.Current;
		if (_facts == null || !IsApplicable(_stage.Current, _enabled, villages?.Count ?? 0))
		{
			ReleaseOverlay();
			return;
		}
		if (_overlay == null)
		{
			_overlay = new VillageOverlay { Name = "Villages", ZIndex = _drawOrder };
			SetOpacity(_opacity);
			_host.AddChild(_overlay);
			dataChanged = true;
		}
		if (dataChanged) _overlay.SetPoints(_facts, villages);
	}

	void ReleaseOverlay()
	{
		if (_overlay == null) return;
		// Detach immediately so a same-frame reactivation cannot draw the retired node.
		_host.RemoveChild(_overlay);
		_overlay.QueueFree();
		_overlay = null;
	}

	public void UpdateCamera(Camera3D camera) => _overlay?.UpdateCamera(camera);

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		_villages.Changed -= Refresh;
		_stage.Changed -= Refresh;
		ReleaseOverlay();
		_facts = null;
	}
}
