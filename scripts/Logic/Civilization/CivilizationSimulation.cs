using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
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
	const float MinimumPopulation = 1f;

	readonly record struct SettlementState(int CellIndex, float Population);

	readonly Ball _ball;
	readonly float[] _capacity;
	readonly CivilizationRules _rules;
	readonly SettlementSites _sites;
	readonly List<SettlementState> _settlements = new();
	readonly List<SettlementState> _committedSettlements = new();
	int _committedTurn = -1;
	CivilizationSnapshot _lastCapture;
	int? _stableSince;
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
		_sites = new SettlementSites(ball.CellNeighbors, _capacity, rules.SplitSearchHops);
		PlaceInitialSettlements(seed);
	}

	public int Turn => _turn;
	public int SettlementCount => _settlements.Count;

	/// <summary>推进一个回合：先人口增长，再从超载村庄分裂，最后回合号 +1。</summary>
	public void AdvanceTurn()
	{
		if (_turn == int.MaxValue) throw new InvalidOperationException("已到达最大回合数。");
		if (!_stableSince.HasValue) AdvanceSettlements();
		_turn++;
	}

	void AdvanceSettlements()
	{
		int previousCount = _settlements.Count;
		bool populationChanged = GrowPopulation();
		SplitOverloadedSettlements();
		// 固定承载与规则下，实际浮点人口和占地均未变化才会进入稳态。显示用的整数人口不能作判据。
		if (!populationChanged && previousCount == _settlements.Count) _stableSince = _turn;
	}

	/// <summary>只保留最近一次提交的原始浮点人口与格号。成功构建完整帧后才更新恢复点。</summary>
	internal void CommitTurn()
	{
		if (_committedTurn == _turn) return;
		if (_stableSince == null || _committedTurn < _stableSince)
		{
			_committedSettlements.EnsureCapacity(_settlements.Count);
			_committedSettlements.Clear();
			_committedSettlements.AddRange(_settlements);
		}
		_committedTurn = _turn;
	}

	internal void RestoreCommittedTurn()
	{
		if (_committedTurn < 0) throw new InvalidOperationException("尚未提交完整回合。");
		_settlements.Clear();
		_settlements.AddRange(_committedSettlements);
		_sites.Reset();
		foreach (var settlement in _settlements) _sites.Occupy(settlement.CellIndex);
		_turn = _committedTurn;
		_stableSince = null;
		_lastCapture = null;
	}

	/// <summary>同一回合复用快照。未改变的村庄值可跨回合共享。</summary>
	public CivilizationSnapshot Capture()
	{
		if (_lastCapture?.Turn == _turn) return _lastCapture;
		if (_stableSince is int start && _lastCapture?.Turn >= start)
		{
			_lastCapture = _lastCapture.WithTurn(_turn);
			return _lastCapture;
		}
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
			if (!_sites.IsHabitable(cell)) continue;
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

	bool GrowPopulation()
	{
		bool changed = false;
		// 增长阶段只更新人口，分裂在下一阶段执行，遍历期间列表长度固定。
		foreach (ref var settlement in CollectionsMarshal.AsSpan(_settlements))
		{
			float capacity = _capacity[settlement.CellIndex];
			if (capacity <= 0f) continue;
			float population = settlement.Population;
			population += population * _rules.GrowthRate * (1f - population / capacity);
			population = MathF.Max(MinimumPopulation, MathF.Min(population, capacity));
			if (population == settlement.Population) continue;
			changed = true;
			settlement = settlement with { Population = population };
		}
		return changed;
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
			if (!_sites.TryFindExpansionSite(settlement.CellIndex, out int targetCell)) continue;

			float daughterPopulation = settlement.Population * _rules.SplitPopulationShare;
			_settlements[index] = settlement with { Population = settlement.Population - daughterPopulation };
			AddSettlement(targetCell, daughterPopulation);
		}
	}

	void AddSettlement(int cell, float population)
	{
		_sites.Occupy(cell);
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
