using World.Data;
using Godot;
using World.Logic;
using World.Utils;

namespace World.Render;

/// <summary>每个世界只上传一次河道网格。月份变化只替换锚点纹理，几何与样式都就绪后再显示。</summary>
public sealed partial class RiverLineOverlay : MapMeshOverlay, IMapZoomBlendLayer, IPreparedMapLayer
{
	const string ShaderPath = "res://shaders/river_surface.gdshader";
	readonly LatestTask<RiverLineGeometry> _geometryWork = new();
	readonly LatestTask<MapTextureData> _styleWork = new();
	WorldFacts _facts;
	RiverStyleTable _styles;
	RibbonMeshUpload _upload;
	ArrayMesh _active;
	ImageTexture _styleTexture;
	ShaderMaterial _shaderMat;
	int _requestedMonth;
	int _displayedMonth = -1;
	static readonly RiverLayerRule DefaultRule = new();
	RiverLayerRule _rule = DefaultRule;
	MapZoomBlend _zoom = MapZoomBlend.At(MapZoomLevel.Medium);
	public MapOverlay Overlay => MapOverlay.Rivers;

	public void SetZoomBlend(MapZoomBlend blend)
	{
		_zoom = blend;
		_shaderMat?.SetShaderParameter("u_channel_visibility", new Vector3(
			_rule.MainChannels.Sample(blend), _rule.RegionalTributaries.Sample(blend), _rule.MinorTributaries.Sample(blend)));
	}

	public void SetContext(WorldFacts facts, MapMode mode, bool enabled)
	{
		if (!ReferenceEquals(_facts, facts)) ReleaseResources();
		_rule = mode.Layers.RuleFor(Overlay) as RiverLayerRule ?? DefaultRule;
		_shaderMat?.SetShaderParameter("u_natural", _rule.NaturalBanks);
		if (!enabled || facts?.RiverLines == null || facts.RiverTopology == null || facts.RiverLines.LineCells.Count == 0)
		{
			CancelPending();
			Visible = false;
			return;
		}

		_facts = facts;
		int month = mode?.SelectedMonth ?? 0;
		if (month is < 0 or > 12) month = 0;
		if (month != _requestedMonth) _styleWork.Cancel();
		_requestedMonth = month;
		Visible = _active != null && _displayedMonth == month;
		if (Visible || _geometryWork.Pending) return;
		if (_styles == null)
			_geometryWork.Start(token => RiverLineGeometry.Build(facts, token));
		else if (!_styleWork.Pending && _displayedMonth != month)
			RequestStyles(_styles, month);
	}

	void RequestStyles(RiverStyleTable styles, int month)
		=> _styleWork.Start(token => styles.PrepareMonth(month, token));

	bool IPreparedMapLayer.FinishPreparation(TimeBudget budget)
	{
		if (!_geometryWork.Pending && !_styleWork.Pending && _upload == null) return true;
		try
		{
			if (_geometryWork.Pending)
			{
				if (budget.Expired || !_geometryWork.TryTake(out var data)) return false;
				if (data.Surfaces.Length == 0) return true;
				if (!EnsureShaderMaterial()) throw new System.InvalidOperationException("河流材质不可用。");
				_styles = data.Styles;
				_upload = new RibbonMeshUpload(data.Surfaces);
				RequestStyles(_styles, _requestedMonth);
			}
			if (_upload != null)
			{
				if (!_upload.TryFinish(budget, out _active)) return false;
				_upload = null;
				Mesh = _active;
				ApplyLayerMaterial(_shaderMat);
			}
			if (_styleWork.Pending)
			{
				if (budget.Expired || !_styleWork.TryTake(out var data)) return false;
				UploadStyles(data);
				_displayedMonth = _requestedMonth;
			}
			Visible = true;
			return true;
		}
		catch
		{
			CancelPending();
			throw;
		}
	}

	void UploadStyles(MapTextureData data)
	{
		using var image = Image.CreateFromData(data.Width, data.Height, false, Image.Format.Rgbaf, data.Pixels);
		if (_styleTexture != null)
		{
			_styleTexture.Update(image);
			return;
		}
		_styleTexture = ImageTexture.CreateFromImage(image);
		using Variant texture = _styleTexture;
		_shaderMat.SetShaderParameter("u_river_styles", texture);
	}

	void IPreparedMapLayer.CancelPreparation() => CancelPending();

	void CancelPending()
	{
		_geometryWork.Cancel();
		_styleWork.Cancel();
		_upload?.Dispose();
		_upload = null;
		if (_active == null) _styles = null;
	}

	public void ReleaseResources()
	{
		CancelPending();
		_facts = null;
		_styles = null;
		_displayedMonth = -1;
		if (_active != null)
		{
			Mesh = null;
			_active.Dispose();
			_active = null;
		}
		if (_shaderMat != null)
		{
			MaterialOverride = null;
			_shaderMat.Dispose();
			_shaderMat = null;
		}
		_styleTexture?.Dispose();
		_styleTexture = null;
	}
	public override void _ExitTree() => ReleaseResources();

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
		_shaderMat.SetShaderParameter("u_use_river_styles", true);
		SetZoomBlend(_zoom);
		_shaderMat.SetShaderParameter("u_natural", _rule.NaturalBanks);
		_shaderMat.SetShaderParameter("u_detail_span", _facts.Ball.Radius * 100f / PlanetGeometry.PhysicalRadiusKm);
		_shaderMat.SetShaderParameter("u_viewport", new Vector2(1920f, 1080f));
		return true;
	}

}
