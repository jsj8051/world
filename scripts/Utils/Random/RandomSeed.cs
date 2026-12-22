using System;

namespace World.Utils;

internal static class RandomSeed
{
	internal static int Next(Random random = null)
		=> (int)(random ?? Random.Shared).NextInt64(int.MinValue, (long)int.MaxValue + 1);
}
