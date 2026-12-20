using System;
using System.Collections.Generic;
using World.Utils;

namespace World.Data;

/// <summary>离散归属尚未消费的整板逆旋转。连续的陆壳库存和高程不使用这份余量。</summary>
internal sealed class PlateCoverageState
{
	internal IReadOnlyList<RotationD> PendingInverse { get; }

	internal PlateCoverageState(RotationD[] pendingInverse)
		=> PendingInverse = Array.AsReadOnly((RotationD[])pendingInverse.Clone());
}
