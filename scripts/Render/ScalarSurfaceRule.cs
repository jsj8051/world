using System;
using World.Logic;

namespace World.Render;

/// <summary>同一等级函数供纹理、点选说明和地图导出使用。气候图用第二通道区分海陆。</summary>
public sealed record ScalarSurfaceRule(MapSurfaceLayer Layer, Func<WorldFacts, int, int, int> LevelAt,
	ScalarScale Scale, bool UseLandMask = false) : MapSurfaceRule(Layer);
