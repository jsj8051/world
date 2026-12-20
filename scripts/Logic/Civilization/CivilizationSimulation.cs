using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Godot;
using World.Data;
using World.Data.Civilization;
using World.H3Grid;

namespace World.Logic;

/// <summary>
/// 轻量文明演化：在只读世界网格上维护村庄与人口，按回合推进并在超载时分裂。
/// 只读网格与承载场；所有遍历按格号有序，同种子 + 同世界结果逐项一致。
/// </summary>
public sealed class CivilizationSimulation
{
	const float MinimumCellCapacity = 1f;
	const float MinimumPopulation = 1f;

	readonly record struct SettlementState(int CellIndex, float Population);

	readonly Ball _ball;
	readonly float[] _capacity;
	readonly CivilizationRules _rules;
	readonly int[] _settlementOfCell;
	readonly List<SettlementState> _settlements = new();
	readonly HashSet<int> _visited = new();
	readonly Queue<int> _frontier = new();
	CivilizationSnapshot _lastCapture;
	int _turn;

	public CivilizationSimulation(Ball ball, float[] cellCapacity, CivilizationRules rules, int seed)
	{
		_ball = ball ?? throw new ArgumentNullException(nameof(ball));
		if (cellCapacity == null) throw new ArgumentNullException(nameof(cellCapacity));
		if (cellCapacity.Length != ball.CellIds.Length)
			throw new ArgumentException($"承载场长度 {cellCapacity.Length} ≠ 格数 {ball.CellIds.Length}。", nameof(cellCapacity));
		_rules = rules ?? throw new ArgumentNullException(nameof(rules));
		_rules.Validate();
		_capacity = (float[])cellCapacity.Clone();
		_settlementOfCell = new int[_capacity.Length];
		Array.Fill(_settlementOfCell, -1);
		PlaceInitialSettlements(seed);
	}

	public int Turn => _turn;
	public int SettlementCount => _settlements.Count;

	/// <summary>推进一个回合：先人口增长，再从超载村庄分裂，最后回合号 +1。</summary>
	public void AdvanceTurn()
	{
		if (_turn == int.MaxValue) throw new InvalidOperationException("已到达最大回合数。");
		GrowPopulation();
		SplitOverloadedSettlements();
		_turn++;
	}

	/// <summary>同一回合复用快照。未改变的村庄值可跨回合共享。</summary>
	public CivilizationSnapshot Capture()
	{
		if (_lastCapture?.Turn == _turn) return _lastCapture;
		var villages = ImmutableArray.CreateBuilder<Village>(_settlements.Count);
		for (int index = 0; index < _settlements.Count; index++)
		{
			SettlementState settlement = _settlements[index];
			int population = Math.Max(1, (int)MathF.Round(settlement.Population));
			ulong cellId = _ball.CellIds[settlement.CellIndex];
			Village prior = index < _lastCapture?.Villages.Count ? _lastCapture.Villages[index] : null;
			villages.Add(prior?.Population == population && prior.CellId == cellId
				? prior : new Village(index + 1L, cellId, population));
		}
		_lastCapture = new CivilizationSnapshot(_turn, villages.MoveToImmutable(), _lastCapture);
		return _lastCapture;
	}

	void PlaceInitialSettlements(int seed)
	{
		var candidates = new List<(int Cell, float Score)>();
		for (int cell = 0; cell < _capacity.Length; cell++)
		{
			if (_capacity[cell] < MinimumCellCapacity) continue;
			float jitter = 0.85f + 0.3f * Hash01(seed, cell);
			candidates.Add((cell, _capacity[cell] * jitter));
		}
		candidates.Sort((left, right) =>
		{
			int byScore = right.Score.CompareTo(left.Score);
			return byScore != 0 ? byScore : left.Cell.CompareTo(right.Cell);
		});

		float minimumCosine = MathF.Cos((float)_rules.InitialSpacingRad);
		var acceptedDirections = new List<Vector3>();
		foreach (var (cell, _) in candidates)
		{
			if (_settlements.Count >= _rules.InitialSettlements) break;
			Vector3 direction = _ball.CellDirs[cell];
			bool tooClose = false;
			foreach (Vector3 accepted in acceptedDirections)
			{
				if (direction.Dot(accepted) >= minimumCosine)
				{
					tooClose = true;
					break;
				}
			}
			if (tooClose) continue;
			acceptedDirections.Add(direction);
			AddSettlement(cell, _rules.InitialPopulation);
		}
	}

	void GrowPopulation()
	{
		for (int index = 0; index < _settlements.Count; index++)
		{
			SettlementState settlement = _settlements[index];
			float capacity = _capacity[settlement.CellIndex];
			if (capacity <= 0f) continue;
			float population = settlement.Population;
			population += population * _rules.GrowthRate * (1f - population / capacity);
			population = MathF.Max(MinimumPopulation, MathF.Min(population, capacity));
			_settlements[index] = settlement with { Population = population };
		}
	}

	void SplitOverloadedSettlements()
	{
		int existingCount = _settlements.Count;
		for (int index = 0; index < existingCount; index++)
		{
			if (_settlements.Count >= _rules.MaxSettlements) return;
			SettlementState settlement = _settlements[index];
			float capacity = _capacity[settlement.CellIndex];
			if (capacity <= 0f) continue;
			if (settlement.Population < capacity * _rules.SplitPopulationFraction) continue;
			if (!TryFindSplitCell(settlement.CellIndex, out int targetCell)) continue;

			float daughterPopulation = settlement.Population * _rules.SplitPopulationShare;
			_settlements[index] = settlement with { Population = settlement.Population - daughterPopulation };
			AddSettlement(targetCell, daughterPopulation);
		}
	}

	/// <summary>在邻域内找承载最高、且未被占用的空格；同分取格号最小。</summary>
	bool TryFindSplitCell(int originCell, out int targetCell)
	{
		targetCell = -1;
		float bestCapacity = 0f;
		_visited.Clear();
		_frontier.Clear();
		_visited.Add(originCell);
		_frontier.Enqueue(originCell);
		for (int hop = 0; hop < _rules.SplitSearchHops && _frontier.Count > 0; hop++)
		{
			for (int remaining = _frontier.Count; remaining > 0; remaining--)
			{
				int cell = _frontier.Dequeue();
				foreach (int neighbor in _ball.CellNeighbors[cell])
				{
					if (!_visited.Add(neighbor)) continue;
					if (hop + 1 < _rules.SplitSearchHops) _frontier.Enqueue(neighbor);
					if (_settlementOfCell[neighbor] >= 0) continue;
					float capacity = _capacity[neighbor];
					if (capacity < MinimumCellCapacity) continue;
					bool worse = targetCell >= 0
						&& (capacity < bestCapacity || (capacity == bestCapacity && neighbor > targetCell));
					if (worse) continue;
					bestCapacity = capacity;
					targetCell = neighbor;
				}
			}
		}
		return targetCell >= 0 && bestCapacity >= MinimumCellCapacity;
	}

	void AddSettlement(int cell, float population)
	{
		_settlementOfCell[cell] = _settlements.Count;
		_settlements.Add(new SettlementState(cell, MathF.Max(MinimumPopulation, population)));
	}

	/// <summary>确定性 [0,1) 抖动：只依赖种子与格号，不受遍历顺序影响。</summary>
	static float Hash01(int seed, int cellIndex)
	{
		unchecked
		{
			ulong value = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL
				+ (ulong)(uint)cellIndex * 0xD6E8FEB86659FD93UL;
			value ^= value >> 30;
			value *= 0xBF58476D1CE4E5B9UL;
			value ^= value >> 27;
			value *= 0x94D049BB133111EBUL;
			value ^= value >> 31;
			return (value >> 40) * (1f / (1 << 24));
		}
	}
}
