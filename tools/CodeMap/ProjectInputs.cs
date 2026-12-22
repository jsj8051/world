using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class ProjectInputs
{
    public static IEnumerable<CSharpCompilation> Build(string root)
    {
        string tool = Path.Combine(root, "tools", "CodeMap");
        string capture = Path.Combine(tool, "Capture.targets");
        var scan = Directory.CreateTempSubdirectory("world-codemap-");
        try
        {
            string generated = Path.Combine(scan.FullName, "generated");
            var build = new ProcessStartInfo("dotnet")
            {
                ArgumentList =
                {
                    "build", "tests/World.Tests.Local", "-c", "Debug", "-m:1", "-v:q",
                    $"-p:NonExistentFile={scan.FullName}/force-compile",
                    $"-p:CustomAfterMicrosoftCommonTargets={capture}", $"-p:CodeMapDir={scan.FullName}",
                    "-p:EmitCompilerGeneratedFiles=true", $"-p:CompilerGeneratedFilesOutputPath={generated}"
                }
            };
            if (File.Exists("tests/World.Tests.Local/obj/project.assets.json") &&
                File.Exists(".godot/mono/temp/obj/project.assets.json"))
                build.ArgumentList.Add("--no-restore");
            using var child = Process.Start(build)!;
            child.WaitForExit();
            if (child.ExitCode != 0) throw new InvalidOperationException("请先修复上面的 Debug 构建错误。");

            // 按项目引用顺序绑定源码，保留 friend assembly、编译常量及 Godot 生成类型。
            var projects = new Dictionary<string, CSharpCompilation>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in new[] { "World.Simulation", "world", "World.Tests.Local" })
            {
                string[] Read(string suffix) => File.ReadAllLines(Path.Combine(scan.FullName, name + suffix));
                if (!LanguageVersionFacts.TryParse(Read(".language").Single(), out var version))
                    throw new InvalidDataException($"{name} 的 C# 版本无法解析。");
                var options = new CSharpParseOptions(version, preprocessorSymbols: Read(".symbols"));
                IEnumerable<string> paths = Read(".sources");
                if (name == "world")
                    paths = paths.Concat(Directory.EnumerateFiles(generated, "*.cs", SearchOption.AllDirectories));
                var trees = paths.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(path), options,
                    Path.GetRelativePath(root, path).Replace('\\', '/')));
                var refs = Read(".references").Select(path =>
                    projects.TryGetValue(Path.GetFileNameWithoutExtension(path), out var dependency)
                        ? (MetadataReference)dependency.ToMetadataReference()
                        : MetadataReference.CreateFromFile(path));
                var kind = name == "World.Tests.Local" ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary;
                var project = CSharpCompilation.Create(name, trees, refs, new CSharpCompilationOptions(kind, allowUnsafe: true));
                var error = project.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
                if (error != null) throw new InvalidOperationException(error.ToString());
                projects.Add(name, project);
                yield return project;
            }
        }
        finally
        {
            scan.Delete(recursive: true);
        }
    }
}
