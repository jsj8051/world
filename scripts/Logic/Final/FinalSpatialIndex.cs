using System;
using System.Collections.Generic;
using Godot;                 // 仅 Vector3 结构体（纯值类型）；测试宿主可用
using World.H3Grid;    // Ball（H3 球壳数据层）+ BallGeoIndex（dir→cell 换算）

namespace World.Logic;

// Final 空间索引：索引 Final World 的事实（陆块 / 河流），不是任何生成器的内部状态。
// v1 刻意窄：面状事实（陆块 / 河流）用多源 BFS 距离场，O(n) 预计算一次，逐格查询 O(1)；
// 点状事实（山系 / 火山锚点，数量 ~10–30）用 O(K) 暴力，数量上千才值得 KD-tree。
// 距离口径 = H3 图距（跳数），与 FinalDistToCoast / DistToLand 同口径；km 换算 = 跳数 × 格宽（调用方按 res 折算）。
// 消费者（River 第二批 / Settlement / Biome / 道路 / 政治地理）只问 nearest / distance / within。
// 验收原则：nearest 必须同时验证距离与对象身份（label）——BFS 结构对而 label 错时 distance 全对但"是谁"失效
// （实测河流 label 恒 0 时全部 dist 正确、NearestRiver 恒返回格 0）。钉子见 Nearest*_MatchesBruteForce /
// NearestRiver_Behavior。
// RiverNetwork 不得依赖本类：基础水文拓扑由自身 flow graph 决定，本类只做二级操作（排序 / 邻近挂接 / 查询）。
public sealed class FinalSpatialIndex
{
	/// <summary>每格最近陆块号（含海格——海上问"最近的陆"即得；陆格 = 自身）。</summary>
	public int[] NearestLandmassId { get; private set; } = Array.Empty<int>();
	/// <summary>每格到最近陆块的图距（跳数；陆格 = 0）。</summary>
	public int[] NearestLandmassDistHops { get; private set; } = Array.Empty<int>();
	/// <summary>每格最近河流格索引（−1 = 无河流数据）与其图距。</summary>
	public int[] NearestRiverCell { get; private set; } = Array.Empty<int>();
	public int[] NearestRiverDistHops { get; private set; } = Array.Empty<int>();

	readonly Ball _ball;

	public FinalSpatialIndex(Ball ball)
	{
		_ball = ball ?? throw new ArgumentNullException(nameof(ball));
	}

	/// <summary>
	/// 用已保存的查询索引装配（导入地图用）：直接写入四张逐格表，不重跑 BFS。
	/// 最近对象身份与距离全部来自文件；只校验与格数等长，不对照地形。
	/// </summary>
	internal static FinalSpatialIndex FromSaved(Ball ball, int[] nearestLandmassId,
		int[] nearestLandmassDistHops, int[] nearestRiverCell, int[] nearestRiverDistHops)
	{
		if (ball == null) throw new ArgumentNullException(nameof(ball));
		if (nearestLandmassId == null) throw new ArgumentNullException(nameof(nearestLandmassId));
		if (nearestLandmassDistHops == null) throw new ArgumentNullException(nameof(nearestLandmassDistHops));
		if (nearestRiverCell == null) throw new ArgumentNullException(nameof(nearestRiverCell));
		if (nearestRiverDistHops == null) throw new ArgumentNullException(nameof(nearestRiverDistHops));

		int cellCount = ball.CellDirs.Length;
		if (nearestLandmassId.Length != cellCount || nearestLandmassDistHops.Length != cellCount
			|| nearestRiverCell.Length != cellCount || nearestRiverDistHops.Length != cellCount)
			throw new ArgumentException(
				$"查询索引逐格表长度不一致：格数 {cellCount}、陆块 {nearestLandmassId.Length}、"
				+ $"陆块距离 {nearestLandmassDistHops.Length}、河流 {nearestRiverCell.Length}、"
				+ $"河流距离 {nearestRiverDistHops.Length}");

		var index = new FinalSpatialIndex(ball);
		index.NearestLandmassId = (int[])nearestLandmassId.Clone();
		index.NearestLandmassDistHops = (int[])nearestLandmassDistHops.Clone();
		index.NearestRiverCell = (int[])nearestRiverCell.Clone();
		index.NearestRiverDistHops = (int[])nearestRiverDistHops.Clone();
		return index;
	}

	/// <summary>预计算全部距离场（O(n)；一次构建，此后查询 O(1)/O(K)）。</summary>
	public void Generate(TerrainPipeline terrain, IReadOnlyList<int> riverCells)
	{
		if (terrain == null) throw new ArgumentNullException(nameof(terrain));
		int n = _ball.CellDirs.Length;

		// 陆块：FinalLandmassId ≥ 0 的格为源（label = 陆块号），多源 BFS 溢出到海
		(NearestLandmassId, NearestLandmassDistHops) = MultiSourceBfs(
			_ball, i => (terrain.FinalLand[i], terrain.FinalLandmassId[i]));

		// 河流：河流格为源（label = 源格索引——查询返回最近河流格索引）
		var riverSet = new HashSet<int>(riverCells);
		(NearestRiverCell, NearestRiverDistHops) = MultiSourceBfs(
			_ball, i => (riverSet.Contains(i), i));
	}

	// 查询 API（nearest / distance / within）

	/// <summary>最近陆块号（任意方向；格粒度）。</summary>
	public int NearestLandmass(Vector3 dir) => CellAt(dir) is int i && i >= 0 ? NearestLandmassId[i] : -1;

	/// <summary>到最近陆块的图距（跳数）。</summary>
	public int DistanceToNearestLandmass(Vector3 dir) => CellAt(dir) is int i && i >= 0 ? NearestLandmassDistHops[i] : -1;

	/// <summary>最近河流格索引（−1 = 世界无河流数据）。</summary>
	public int NearestRiver(Vector3 dir) => CellAt(dir) is int i && i >= 0 ? NearestRiverCell[i] : -1;

	/// <summary>到最近河流的图距（跳数；无河流数据 = −1）。</summary>
	public int DistanceToNearestRiver(Vector3 dir) => CellAt(dir) is int i && i >= 0 ? NearestRiverDistHops[i] : -1;

	/// <summary>within 语义：到最近河流 ≤ maxHops。</summary>
	public bool WithinRiver(Vector3 dir, int maxHops) =>
		DistanceToNearestRiver(dir) is int d && d >= 0 && d <= maxHops;

	/// <summary>方向 → 本索引格表下标（dir → H3 格 → 全局下标；任意点查询的格粒度换算）。
	/// 公式统一在 `BallGeoIndex.CellAt`。</summary>
	private int CellAt(Vector3 dir) => BallGeoIndex.CellAt(_ball, dir);

	/// <summary>多源 BFS 距离场：源格带 label，等权边扩散——每格首次到达即最近源
	/// （label/dist 双场；BFS 队列序固定 ⇒ 确定性）。</summary>
	private static (int[] label, int[] dist) MultiSourceBfs(
		Ball ball, Func<int, (bool isSource, int label)> sourceOf)
	{
		int n = ball.CellDirs.Length;
		var label = new int[n];
		var dist = new int[n];
		Array.Fill(label, -1);
		Array.Fill(dist, -1);
		var queue = new Queue<int>(n);
		for (int i = 0; i < n; i++)
		{
			var (isSource, lb) = sourceOf(i);
			if (!isSource || lb < 0) continue;
			label[i] = lb;
			dist[i] = 0;
			queue.Enqueue(i);
		}
		var neighbors = ball.CellNeighbors;
		while (queue.Count > 0)
		{
			int i = queue.Dequeue();
			foreach (int j in neighbors[i])
			{
				if (dist[j] >= 0) continue;
				label[j] = label[i];
				dist[j] = dist[i] + 1;
				queue.Enqueue(j);
			}
		}
		return (label, dist);
	}
}
