using Godot;
using World.H3Grid;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>首次进入近景时准备格界。离开近景取消未完成的工作，完整网格随球壳复用。</summary>
internal sealed partial class CellBorderOverlay : MapMeshOverlay, IMapLayer, IPreparedMapLayer
{
    readonly LatestTask<Vector3[][]> _work = new();
    MeshBatchUpload<Vector3[]> _upload;
    ShaderMaterial _material;
    Ball _ball;
    public MapOverlay Overlay => MapOverlay.CellBorders;

    public void SetContext(WorldFacts facts, MapMode mode, bool enabled)
    {
        if (_ball != facts.Ball) ReleaseResources();
        _ball = facts.Ball;
        Visible = enabled && Mesh != null;
        if (!enabled)
        {
            CancelPreparation();
            return;
        }
        if (Mesh != null || _work.Pending || _upload != null) return;
        var ball = _ball;
        _work.Start(token => CellBorderGeometry.Build(ball, token));
    }

    bool IPreparedMapLayer.FinishPreparation(TimeBudget budget)
    {
        if (_work.Pending)
        {
            if (budget.Expired || !_work.TryTake(out var batches)) return false;
            if (!ShaderMaterialFactory.TryCreate("res://shaders/cell_borders.gdshader", "[GRID]", out _material))
                throw new System.InvalidOperationException("格界材质不可用。");
            _upload = new MeshBatchUpload<Vector3[]>(batches,
                static (mesh, vertices) => MeshSurfaceUpload.Add(mesh, Mesh.PrimitiveType.Lines, vertices));
        }
        if (_upload == null) return true;
        try
        {
            if (!_upload.TryFinish(budget, out var mesh)) return false;
            _upload = null;
            Mesh = mesh;
            ApplyLayerMaterial(_material);
            CastShadow = ShadowCastingSetting.Off;
            Visible = true;
            return true;
        }
        catch
        {
            CancelPreparation();
            throw;
        }
    }

    public void UpdateCamera(Camera3D camera) { }

    public void CancelPreparation()
    {
        _work.Cancel();
        _upload?.Dispose();
        _upload = null;
        if (Mesh != null) return;
        _material?.Dispose();
        _material = null;
    }

    public void ReleaseResources()
    {
        var mesh = Mesh;
        Mesh = null;
        MaterialOverride = null;
        mesh?.Dispose();
        CancelPreparation();
        _ball = null;
    }

    public override void _ExitTree() => ReleaseResources();
}
