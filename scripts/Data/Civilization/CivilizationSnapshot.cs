using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace World.Data.Civilization;

/// <summary>一个完整回合的只读村庄表。格号索引随位置变化重建，人口变化不影响已发布的索引。</summary>
public sealed class CivilizationSnapshot
{
	readonly Dictionary<ulong, int> _indexByCell;

	public int Turn { get; }
	public IReadOnlyList<Village> Villages { get; }
	public IReadOnlyCollection<ulong> OccupiedCells => _indexByCell.Keys;
	public int TotalPopulation { get; }

	public CivilizationSnapshot(int turn, Village[] villages)
		: this(turn, (villages ?? throw new ArgumentNullException(nameof(villages))).ToImmutableArray(), null) { }

	CivilizationSnapshot(CivilizationSnapshot source, int turn)
	{
		Turn = turn;
		Villages = source.Villages;
		TotalPopulation = source.TotalPopulation;
		_indexByCell = source._indexByCell;
	}

	internal CivilizationSnapshot WithTurn(int turn) => new(this, turn);

	internal CivilizationSnapshot(int turn, ImmutableArray<Village> villages, CivilizationSnapshot previous)
	{
		if (turn < 0) throw new ArgumentOutOfRangeException(nameof(turn));
		Turn = turn;
		Villages = villages;
		bool samePositions = previous?.Villages.Count == villages.Length;
		long total = 0;
		for (int index = 0; index < villages.Length; index++)
		{
			Village village = villages[index] ?? throw new ArgumentException("村庄表不能包含空项。", nameof(villages));
			samePositions = samePositions && previous.Villages[index].CellId == village.CellId;
			total += village.Population;
		}
		if (total > int.MaxValue)
			throw new ArgumentOutOfRangeException(nameof(villages), total, "总人口超出 int 范围。");
		TotalPopulation = (int)total;
		_indexByCell = samePositions ? previous._indexByCell : BuildIndex(villages);
	}

	static Dictionary<ulong, int> BuildIndex(ImmutableArray<Village> villages)
	{
		var indexByCell = new Dictionary<ulong, int>(villages.Length);
		for (int index = 0; index < villages.Length; index++)
			indexByCell.Add(villages[index].CellId, index);
		return indexByCell;
	}

	public bool TryGetPopulation(ulong cellId, out int population)
	{
		bool found = _indexByCell.TryGetValue(cellId, out int index);
		population = found ? Villages[index].Population : 0;
		return found;
	}
}
