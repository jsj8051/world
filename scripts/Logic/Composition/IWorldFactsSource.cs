namespace World.Logic;

/// <summary>
/// 只读世界事实来源：生成结果和导入地图都实现它；消费方不拿生成器或参数。
/// </summary>
public interface IWorldFactsSource
{
	WorldFacts Facts { get; }
}

internal sealed record FixedWorldFactsSource(WorldFacts Facts) : IWorldFactsSource;
