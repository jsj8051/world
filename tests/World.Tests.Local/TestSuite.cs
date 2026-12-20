using System;
using System.Collections.Generic;

namespace World.Tests;

internal sealed record TestCase(string Name, Action Run);

/// <summary>一组可独立运行的逻辑测试；实现者自己声明套件名与用例，Program 只负责发现与调度。</summary>
internal interface ITestSuite
{
	string Name { get; }
	int Order { get; }
	IReadOnlyList<TestCase> Cases();
}
