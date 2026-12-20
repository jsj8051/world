using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>按当前月份显示靠近球面的河网。后台仅处理河流几何，节点、材质、上传由场景线程负责。</summary>
public sealed partial class RiverLineOverlay : MeshInstance3D, IMapLayer, IPreparedMapLayer
{
	const string ShaderPath = "res://shaders/river_surface.gdshader";
	readonly LatestTask<RiverMeshData> _work = new();
	RiverLineGeometry _geometry;
	int _month;
	bool _natural;
	ShaderMaterial _shaderMat;

	public void SetContext(WorldFacts facts, MapMode mode)
	{
		_work.Cancel();
		Visible = false;
		if (facts?.RiverLines == null || facts.RiverTopology == null || facts.RiverLines.LineCells.Count == 0)
		{
			_geometry = null;
			Mesh = null;
			return;
		}
		int month = mode?.SelectedMonth ?? 0;
		if (month > facts.Rivers.MonthlyDischargeM3s.Length) month = 0;
		_natural = mode is TerrainMode;
		_shaderMat?.SetShaderParameter("u_natural", _natural);
		var geometry = ReferenceEquals(_geometry?.Facts, facts) ? _geometry : null;
		if (geometry != null && _month == month)
		{
			Visible = true;
			return;
		}
		_work.Start(token => (geometry ?? new RiverLineGeometry(facts, token)).PrepareMonth(month, token));
	}

	public bool FinishPreparation()
	{
		if (!_work.Pending) return true;
		if (!_work.TryTake(out var data)) return false;
		if (!EnsureShaderMaterial()) return true;
		if (!ReferenceEquals(data.Geometry, _geometry) && data.Geometry.Conflicts > 0)
			GD.PushWarning($"[RIVER] 河网拓扑冲突 {data.Geometry.Conflicts} 处，已保留首条下游。");
		var mesh = new ArrayMesh();
		data.Branches.UploadTo(mesh);
		data.Main.UploadTo(mesh);
		data.Mouths.UploadTo(mesh);
		_geometry = data.Geometry;
		_month = data.Month;
		_shaderMat.SetShaderParameter("u_natural", _natural);
		_shaderMat.SetShaderParameter("u_detail_span", _geometry.Facts.Ball.Radius * 100f / SphericalFbmNoise.WorldRadiusKm);
		Mesh = mesh;
		MaterialOverride = _shaderMat;
		Visible = true;
		return true;
	}

	public void StopPreparing() => _work.Cancel();
	public override void _ExitTree() => StopPreparing();

	/// <summary>相机只喂 shader 参数（视口尺寸），几何与网格不动。</summary>
	public void UpdateCamera(Camera3D camera)
	{
		if (!Visible || _shaderMat == null) return;
		var viewport = camera?.GetViewport();
		if (viewport != null) _shaderMat.SetShaderParameter("u_viewport", (Vector2)viewport.GetTexture().GetSize());
	}

	bool EnsureShaderMaterial()
	{
		if (_shaderMat != null) return true;
		if (!ShaderMaterialFactory.TryCreate(ShaderPath, "[RIVER]", out _shaderMat)) return false;
		_shaderMat.SetShaderParameter("u_viewport", new Vector2(1920f, 1080f));
		return true;
	}

}
