using System;

namespace World.Data
{
	/// <summary>A village identity, its H3 cell location and current population, independent of rendering.</summary>
	public sealed class Village
	{
		public long Id { get; }
		public ulong CellId { get; }
		public int Population { get; }

		public Village(long id, ulong cellId, int population = 0)
		{
			if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
			if (cellId == 0) throw new ArgumentOutOfRangeException(nameof(cellId));
			if (population < 0) throw new ArgumentOutOfRangeException(nameof(population));
			Id = id;
			CellId = cellId;
			Population = population;
		}
	}
}
