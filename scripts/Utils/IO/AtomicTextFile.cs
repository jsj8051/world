using System;
using System.IO;
using System.Text;

namespace World.Utils;

/// <summary>同目录临时文件先写入并刷盘，再原子发布；失败时不截断目标文件。</summary>
internal static class AtomicTextFile
{
	public static void Write(string path, string text)
	{
		ArgumentNullException.ThrowIfNull(text);
		string target = RootRelativePath.NormalizeAbsolute(path);
		string directory = Path.GetDirectoryName(target);
		Directory.CreateDirectory(directory);
		string temporary = Path.Combine(directory, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".tmp");
		try
		{
			using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				byte[] bytes = new UTF8Encoding(false).GetBytes(text);
				stream.Write(bytes);
				stream.Flush(flushToDisk: true);
			}
			if (File.Exists(target)) File.Replace(temporary, target, null);
			else File.Move(temporary, target);
		}
		finally
		{
			if (File.Exists(temporary)) File.Delete(temporary);
		}
	}
}
