using Godot;
using World.Application.Generation;
using World.Application.Loading;
using World.Data.Generation;
using World.Infrastructure.Maps;

namespace World.Tests;

/// <summary>
/// 验证用样本导出：无头生成一次世界并导出 <c>.wmap</c>，
/// 打印相对游戏根目录路径供 <c>MapBrowserLoadCheck</c> 使用。
/// 用法：godot --headless --path . res://tests/scenes/MapSampleExport.tscn
/// </summary>
public partial class MapSampleExport : Node
{
	public override void _Ready()
	{
		var spec = WorldGenerationSpecs.Create(new GenerationConfig());
		var map = new WorldGenerationJob().Run(spec, WorldGenerationPresets.Production, default);
		string path = GeneratedMapStorage.Save(map, World.Infrastructure.GamePaths.GameDirectory);
		if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(World.Utils.RootRelativePath.Resolve(World.Infrastructure.GamePaths.GameDirectory, path)))
		{
			GD.PushError($"[SAMPLE] 导出失败：{path}");
			GetTree().Quit(1);
			return;
		}

		GD.Print($"[SAMPLE] path={path}");
		GetTree().Quit(0);
	}
}
