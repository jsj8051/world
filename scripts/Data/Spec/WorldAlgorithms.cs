using System;

namespace World.Data;

/// <summary>在所属步骤内稳定的算法标识。版本从 1 开始，省略时使用第 1 版。</summary>
public sealed record AlgorithmChoice(string Id, int Version = 1)
{
	internal string RequireVersionOne(string step)
	{
		if (string.IsNullOrWhiteSpace(Id))
			throw new ArgumentException($"{step} 缺少算法标识");
		if (Version != 1)
			throw new ArgumentException($"{step} 不支持算法 {Id} 的版本 {Version}，要求版本 1");
		return Id;
	}

	internal ArgumentException Unknown(string step) => new($"{step} 未登记算法 {Id}，版本 {Version}");
}

/// <summary>任务草稿只填写需要覆盖的步骤。解析后的整图选择逐项具名，不含实现对象。</summary>
public sealed record WorldAlgorithms
{
	public AlgorithmChoice Growth { get; init; }
	public AlgorithmChoice Coast { get; init; }
	public AlgorithmChoice Relief { get; init; }
	public AlgorithmChoice Basins { get; init; }
	public AlgorithmChoice Routing { get; init; }
	public AlgorithmChoice Carving { get; init; }
	public AlgorithmChoice Alluvium { get; init; }
	public AlgorithmChoice Deltas { get; init; }
	public AlgorithmChoice Climate { get; init; }
	public AlgorithmChoice Circulation { get; init; }
	public AlgorithmChoice Monthly { get; init; }
	public AlgorithmChoice Soil { get; init; }
	public AlgorithmChoice Supply { get; init; }
	public AlgorithmChoice Classification { get; init; }
	public AlgorithmChoice Runoff { get; init; }
}
