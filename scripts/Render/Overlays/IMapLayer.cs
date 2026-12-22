using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>
/// Common map-layer contract. <see cref="SetContext"/> supplies the committed world facts
/// and mode after any shared surface resources have been bound. Each layer owns its
/// visibility and rendering lifecycle. <see cref="UpdateCamera"/> carries camera changes only.
/// </summary>
public interface IMapLayer
{
	MapOverlay Overlay { get; }
	void SetContext(WorldFacts facts, MapMode mode, bool enabled);
	void UpdateCamera(Camera3D camera);
}

/// <summary>需要随视距变化的图层在首次 SetContext 后接收当前档位，此后只在切档时接收通知。</summary>
public interface IMapZoomLayer : IMapLayer
{
	void SetZoomLevel(MapZoomLevel level);
}

/// <summary>接收初始权重及过渡中的变化，用于调整图层内部的表现。</summary>
public interface IMapZoomBlendLayer : IMapLayer
{
	void SetZoomBlend(MapZoomBlend blend);
}

/// <summary>支持整层视距渐变。图层只需应用 0 到 1 的不透明度。</summary>
public interface IMapLayerOpacity
{
	void SetOpacity(float opacity);
}

/// <summary>将模式声明的绘制顺序应用到空间材质或屏幕标记。</summary>
public interface IMapLayerOrder
{
	void SetDrawOrder(int order);
}

/// <summary>在提交新模式时借用当前标量表面，离开时解除绑定。</summary>
internal interface IScalarFieldLayer
{
	void BindField(ScalarSurface surface);
}

/// <summary>场景线程每帧检查已提交的后台工作，只有数据就绪才上传。</summary>
internal interface IPreparedMapLayer
{
	bool FinishPreparation(TimeBudget budget);
	/// <summary>撤销后台任务和半成品，保留已显示的资源及缓存。</summary>
	void CancelPreparation();
	void ReleaseResources();
}
