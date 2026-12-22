using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using World.Data;

namespace World.Infrastructure.Generation;

/// <summary>读取随游戏发布的世界默认值。用户命名档案由配置会话管理。</summary>
internal static class WorldPreset
{
	const string RelativePath = "res/params/world_params.json";
	static readonly JsonSerializerOptions Options = new()
	{
		ReadCommentHandling = JsonCommentHandling.Skip,
		AllowTrailingCommas = true,
		UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
		Converters = { new JsonStringEnumConverter() },
	};

	internal static WorldSpec Load()
	{
		try
		{
			return Parse(ReadText());
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
		{
			throw new InvalidOperationException($"默认世界参数无法加载（{RelativePath}） {error.Message}", error);
		}
	}

	internal static WorldSpec Parse(string json)
	{
		var spec = JsonSerializer.Deserialize<WorldSpec>(json, Options)
			?? throw new JsonException("世界定义不能为空。");
		if (spec.Plate == null || spec.Terrain == null || spec.Climate == null || spec.OceanFloor == null)
			throw new JsonException("世界定义的板块、地形、气候和海盆配置段不能为 null。");
		spec.OceanFloor.Validate();
		return spec;
	}

	static string ReadText()
	{
		// 编辑器和命令行从程序集所在目录向上定位项目，导出后从资源包读取。
		var directory = new DirectoryInfo(AppContext.BaseDirectory);
		for (int depth = 0; directory != null && depth <= 12; depth++, directory = directory.Parent)
		{
			string path = Path.Combine(directory.FullName, RelativePath);
			if (File.Exists(path)) return File.ReadAllText(path);
		}
		return ReadPackagedText();
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	static string ReadPackagedText()
	{
		using var file = Godot.FileAccess.Open("res://" + RelativePath, Godot.FileAccess.ModeFlags.Read);
		return file?.GetAsText() ?? throw new IOException($"无法读取资源包中的默认参数（{Godot.FileAccess.GetOpenError()}）。");
	}
}
