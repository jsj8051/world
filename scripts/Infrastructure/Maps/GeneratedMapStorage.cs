using System;
using System.IO;
using World.Application.Loading;
using World.Application.Storage;
using World.Data.Maps;
using World.Logic;

namespace World.Infrastructure.Maps;

/// <summary>按地图库约定保存生成结果，存档只依赖已完成的地图事实。</summary>
internal static class GeneratedMapStorage
{
	internal static string Save(WorldGenerationResult map, string gameDirectory)
	{
		ArgumentNullException.ThrowIfNull(map);
		var files = new FileSaveComponent<GeographySnapshot>(new MapPackageFileStorage(), gameDirectory);
		var now = DateTimeOffset.Now;
		var snapshot = GeographySnapshotCapture.Capture(map.Source.Facts, Guid.NewGuid(),
			$"世界 {now:yyyy-MM-dd HH:mm}", $"种子 {map.Seed}", now.ToUniversalTime(), "0.5.0");
		return files.Save(snapshot, Path.Combine(GamePaths.MapDirectory, $"map_{now:yyyyMMdd_HHmmss_fff}.wmap"));
	}
}
