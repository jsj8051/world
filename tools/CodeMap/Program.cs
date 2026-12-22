using System.Text.Json;
using World.Data;
using World.H3Grid;
using World.Logic;

if (args is not ([] or ["--sample"] or ["--trace", _]))
{
    Console.Error.WriteLine("dotnet run --project tools/CodeMap -- [--sample | --trace <record.json>]");
    return 2;
}

try
{
    var root = new DirectoryInfo(AppContext.BaseDirectory);
    while (root != null && !File.Exists(Path.Combine(root.FullName, "world.csproj")))
        root = root.Parent;
    if (root == null) throw new InvalidOperationException("找不到 world.csproj。");

    var trace = args switch
    {
        ["--trace", var file] => GenerationRecord.FromJson(File.ReadAllText(file)),
        ["--sample"] => StaticWorldGenerator.Generate(new Ball(2, PlanetGeometry.ProductionRadius),
            new WorldSpec { Seed = 42 }, style: StaticTerrainStyle.Regional, timing: true).Facts.Generation.Record,
        _ => null
    };

    Directory.SetCurrentDirectory(root.FullName);
    var graph = new CodeGraph();
    foreach (var project in ProjectInputs.Build(root.FullName))
        graph.Analyze(project);

    var report = new
    {
        created = DateTimeOffset.Now,
        files = graph.Files,
        methods = graph.Methods,
        fileEdges = graph.FileEdges.Order().Select(e => new[] { e.From, e.To }),
        methodEdges = graph.MethodEdges.Order().Select(e => new[] { e.From, e.To }),
        trace = trace == null ? null : new
        {
            trace.Resolution, trace.Seed, preset = trace.Preset.ToString(), trace.Status,
            steps = trace.Steps.Select(s => new { s.Output, s.Rule, s.Inputs, s.Reason, s.Status, s.Milliseconds })
        }
    };
    var json = JsonSerializer.Serialize(report, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    using var template = new StreamReader(typeof(CodeGraph).Assembly.GetManifestResourceStream("CodeMap.Report.html")!);
    var html = template.ReadToEnd().Replace("/*REPORT_DATA*/", json);
    var output = Directory.CreateDirectory("tools/CodeMap/bin/report").FullName;
    File.WriteAllText(Path.Combine(output, "code-map.json"), json);
    string page = Path.Combine(output, "index.html");
    File.WriteAllText(page, html);
    Console.WriteLine($"{graph.Files.Count} 个生产文件，{graph.Methods.Count} 个方法，" +
        $"{graph.Methods.Count(m => m.Branches >= 15)} 个分支估值 ≥ 15。");
    Console.WriteLine(page);
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"分析失败，未生成新报告。{error.Message}");
    return 1;
}
