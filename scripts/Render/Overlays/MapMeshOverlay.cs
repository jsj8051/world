using Godot;

namespace World.Render;

/// <summary>空间图层在材质延迟创建、缓存复用和模式切换时都使用当前绘制顺序和不透明度。</summary>
public abstract partial class MapMeshOverlay : MeshInstance3D, IMapLayerOpacity, IMapLayerOrder
{
    int _drawOrder;
    float _opacity = 1f;

    // 自定义透明着色器直接计算最终覆盖率，节点 Transparency 不能保证改变实际输出。
    public void SetOpacity(float opacity)
    {
        _opacity = opacity;
        if (MaterialOverride is ShaderMaterial material) material.SetShaderParameter("u_layer_opacity", opacity);
    }

    public void SetDrawOrder(int order)
    {
        _drawOrder = order;
        if (MaterialOverride is Material material) material.RenderPriority = order;
    }

    protected void ApplyLayerMaterial(ShaderMaterial material)
    {
        material.RenderPriority = _drawOrder;
        material.SetShaderParameter("u_layer_opacity", _opacity);
        MaterialOverride = material;
    }
}
