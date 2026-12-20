using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace World.Tests;

/// <summary>
/// 本地测试跑器：纯 C#，不启引擎、不碰 H3 原生库。
/// 默认只跑快速套件；`--all` 跑全部，`--suite core,climate` 跑指定套件，`--list` 列出套件。
/// </summary>
static class Program
{
	static int _passed;
	static int _failed;
	static readonly ITestSuite[] Suites = DiscoverSuites();

	static int Main(string[] args)
	{
		if (args is ["--civilization-audit"])
		{
			CivilizationTurnAudit.Run();
			return 0;
		}
		if (args.Length is 2 or 3 && args[0] == "--static-climate-audit")
		{
			StaticClimateAudit.Run(args[1].Split(',').Select(int.Parse).ToArray(), args.Length == 3 ? args[2] : null);
			return 0;
		}
		if (args.Length is 3 or 4 && args[0] == "--static-landscape-audit")
		{
			StaticWaterAudit.Run(args[2].Split(',').Select(int.Parse).ToArray(), args.Length == 4 ? args[3] : null,
				Enum.Parse<World.Data.StaticTerrainStyle>(args[1]));
			return 0;
		}
		if (args.Length is 2 or 3 && args[0] == "--static-water-audit")
		{
			StaticWaterAudit.Run(args[1].Split(',').Select(int.Parse).ToArray(), args.Length == 3 ? args[2] : null);
			return 0;
		}
		if (args.Length is 3 or 4 && args[0] == "--static-terrain-audit")
		{
			StaticTerrainAudit.Run(int.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? args[3] : null);
			return 0;
		}
		if (args.Length is 4 or 5 && args[0] == "--earthlike-audit")
		{
			EarthlikeAudit.Run(int.Parse(args[1]), int.Parse(args[2]), args[3], args.Length == 5 ? args[4] : null);
			return 0;
		}
		if (args.Length == 5 && args[0] == "--orogeny-audit")
		{
			PlateMotionAudit.Run(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), args[4], traceOrogeny: true);
			return 0;
		}
		if (args.Length is 5 or 6 or 7 && args[0] == "--plate-motion-audit")
		{
			PlateMotionAudit.Run(int.Parse(args[1]), int.Parse(args[2]), int.Parse(args[3]), args[4],
				args.Length >= 6 ? int.Parse(args[5]) : null, args.Length == 7 ? int.Parse(args[6]) : 0);
			return 0;
		}
		if (args.Length == 4 && args[0] == "--river-network-audit")
		{
			RiverNetworkAudit.Run(int.Parse(args[1]), int.Parse(args[2]), args[3]);
			return 0;
		}
		if (args.Length == 5 && args[0] == "--sculpting-batch-audit")
		{
			if (args[3] is not ("batch" or "complete")) throw new ArgumentException("Mode must be batch or complete.");
			SculptingBatchAudit.Run(int.Parse(args[1]), int.Parse(args[2]), args[3] == "batch", args[4]);
			return 0;
		}
		if (args.Length == 4 && args[0] == "--plate-fracture-audit")
		{
			PlateFractureAudit.Run(int.Parse(args[1]), int.Parse(args[2]), args[3]);
			return 0;
		}
		if (args.Length == 2 && args[0] == "--discrete-rotation-audit")
		{
			DiscreteRotationAudit.Run(int.Parse(args[1]));
			return 0;
		}

		if (args.Length == 1 && args[0] == "--sculpting-production")
		{
			SculptingGenerationTests.ProductionScaleSmoke();
			return 0;
		}

		if (args.Length == 1 && args[0] == "--seasonal-circulation")
			return SeasonalCirculationExperiment.Run();

		if (args.Length == 1 && args[0] == "--conservative-circulation")
			return SeasonalCirculationExperiment.RunConservativeTransport();

		if (args.Length == 1 && args[0] == "--low-wind-audit")
			return SeasonalCirculationExperiment.RunConservativeTransport(SeasonalCirculationExperiment.Audit.LowWind);

		if (args.Length == 1 && args[0] == "--low-wind-thermal")
			return SeasonalCirculationExperiment.RunConservativeTransport(SeasonalCirculationExperiment.Audit.Thermal);

		if (args.Length == 1 && args[0] == "--low-wind-annual")
			return SeasonalCirculationExperiment.RunConservativeTransport(SeasonalCirculationExperiment.Audit.Annual);

		if (args.Length == 1 && args[0] == "--wind-production")
			return ProductionWindCheck.Run();

		if (args.Length == 1 && args[0] == "--pressure-response")
			return PressureResponseAudit.Run();

		if (args.Length == 1 && args[0] == "--monsoon-wind")
			return MonsoonWindAudit.Run();

		if (args.Length == 1 && args[0] == "--controlled-monsoon")
			return ControlledMonsoonAudit.Run();

		if (args.Length == 1 && args[0] == "--pressure-smoothing")
			return PressureSmoothingAudit.Run();

		if (args.Length > 0 && args[0] == "--world-regression")
		{
			if (args.Length > 3 || (args.Length > 1 && !int.TryParse(args[1], out _)))
			{
				Console.Error.WriteLine("Usage: --world-regression [2|4] [report.json]");
				return 2;
			}
			return WorldGenerationRegression.Run(args.Length > 1 ? int.Parse(args[1]) : 2,
				args.Length > 2 ? args[2] : "tests/World.Tests.Local/bin/regression/report.json");
		}

		if (args.Length > 0 && args[0] == "--terrain")
		{
			WorldSmoke.ExportTerrainMap(args.Length > 1 ? int.Parse(args[1]) : 3);
			return 0;
		}

		if (args.Length > 0 && args[0] == "--crust")
		{
			WorldSmoke.ExportCrust(args.Length > 1 ? int.Parse(args[1]) : 3);
			return 0;
		}

		if (args.Length > 0 && args[0] == "--world")
		{
			WorldSmoke.Run(args.Length > 1 ? int.Parse(args[1]) : 3,
				args.Length > 2 && !args[2].StartsWith("--") ? int.Parse(args[2]) : 0,
				Array.IndexOf(args, "--csv") >= 0);
			return 0;
		}

		if (args.Length > 0 && args[0] == "--evolve")
		{
			EvolutionSmoke.Run(args.Length > 1 ? int.Parse(args[1]) : 1,
				args.Length > 2 ? int.Parse(args[2]) : 1);
			return 0;
		}

		if (args.Length > 0 && args[0] == "--evolve-world")
		{
			EvolutionSmoke.CheckWorld(args.Length > 1 ? int.Parse(args[1]) : 4,
				args.Length > 2 ? int.Parse(args[2]) : 100);
			return 0;
		}

		if (args.Length > 0 && args[0] == "--evolve-session")
		{
			EvolutionSessionSmoke.Run();
			return 0;
		}

		if (args.Length > 0 && args[0] == "--evolve-audit")
		{
			EvolutionSmoke.Audit(args.Length > 1 ? int.Parse(args[1]) : 4);
			return 0;
		}

		if (args.Length == 2 && args[0] == "--ridge-transport")
		{
			RidgeTransportAudit.Run(args[1]);
			return 0;
		}

		if (args.Length > 0 && args[0] == "--list")
		{
			ListSuites();
			return 0;
		}

		var selected = SelectSuites(args);
		if (selected == null) return 2;

		Console.WriteLine("World.Tests.Local");
		Console.WriteLine($"套件：{string.Join(", ", selected.Select(suite => suite.Name))}");
		foreach (var suite in selected)
		{
			var cases = suite.Cases();
			int passedBefore = _passed, failedBefore = _failed;
			var clock = Stopwatch.StartNew();
			Console.WriteLine($"\n[{suite.Name}] {cases.Count} 项");
			foreach (var test in cases) Run(test.Name, test.Run);
			Console.WriteLine($"[{suite.Name}] {_passed - passedBefore} passed, {_failed - failedBefore} failed, {clock.Elapsed.TotalSeconds:F2}s");
		}

		Console.WriteLine($"\n{_passed} passed, {_failed} failed");
		return _failed == 0 ? 0 : 1;
	}

	static ITestSuite[] DiscoverSuites()
		=> typeof(Program).Assembly.GetTypes()
			.Where(type => !type.IsAbstract && typeof(ITestSuite).IsAssignableFrom(type))
			.Select(type => (ITestSuite)Activator.CreateInstance(type, nonPublic: true))
			.OrderBy(suite => suite.Order).ThenBy(suite => suite.Name, StringComparer.Ordinal).ToArray();

	static ITestSuite[] SelectSuites(string[] args)
	{
		if (args.Length > 0 && args[0] == "--all") return Suites;

		string requested = null;
		if (args.Length > 0 && args[0].StartsWith("--suite=", StringComparison.Ordinal))
			requested = args[0]["--suite=".Length..];
		else if (args.Length > 1 && args[0] == "--suite")
			requested = args[1];

		if (requested == null)
			return Suites.Where(suite => !DefaultExcluded(suite)).ToArray();

		var names = requested.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		var selected = new List<ITestSuite>();
		foreach (string name in names)
		{
			var suite = Suites.FirstOrDefault(candidate => candidate.Name == name);
			if (suite == null)
			{
				Console.Error.WriteLine($"未知套件：{name}。可用：{string.Join(", ", Suites.Select(candidate => candidate.Name))}");
				return null;
			}
			selected.Add(suite);
		}
		return selected.Distinct().OrderBy(suite => suite.Order).ThenBy(suite => suite.Name, StringComparer.Ordinal).ToArray();
	}

	static bool DefaultExcluded(ITestSuite suite) => suite.Name is "evolution" or "production";

	static void ListSuites()
	{
		Console.WriteLine("可用套件：");
		foreach (var suite in Suites)
			Console.WriteLine($"  {suite.Name,-10} {suite.Cases().Count,3} 项{(DefaultExcluded(suite) ? "（默认跳过）" : "")}");
		Console.WriteLine("\n示例：--suite core,climate  /  --all  /  --suite production");
	}

	internal static void Run(string name, Action test)
	{
		try
		{
			test();
			_passed++;
			Console.WriteLine($"  ok   {name}");
		}
		catch (Exception e)
		{
			_failed++;
			Console.WriteLine($"  FAIL {name}: {e}");
		}
	}

	/// <summary>条件不成立即失败。</summary>
	public static void True(bool condition, string message)
	{
		if (!condition) throw new Exception(message);
	}

	/// <summary>数值落在容差内。</summary>
	public static void Near(double actual, double expected, double tolerance, string message)
	{
		if (Math.Abs(actual - expected) > tolerance)
			throw new Exception($"{message}: 实得 {actual:G6}，期望 {expected:G6} ± {tolerance:G3}");
	}

	/// <summary>动作必须抛异常。</summary>
	public static void Throws(Action action, string message)
	{
		try { action(); }
		catch { return; }
		throw new Exception($"{message}（没有抛异常）");
	}
}
