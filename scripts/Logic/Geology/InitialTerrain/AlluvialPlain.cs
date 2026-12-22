using System;
using World.Utils;

namespace World.Logic;

/// <summary>沿低地大河塑造缓倾的冲积平原。只收缓直接汇入干流的低岸，支流河床保留自身纵坡。</summary>
internal static class AlluvialPlain
{
	internal static float BankHeightM(float bank, float channel, float sea, double bankUpstreamKm2, double channelUpstreamKm2)
	{
		float rise = bank - channel;
		if (rise <= 0 || rise >= 160 || channel - sea >= 650 || bankUpstreamKm2 >= 30_000) return bank;
		float supply = MathOps.Smoothstep(35_000, 220_000, (float)(channelUpstreamKm2 - bankUpstreamKm2));
		float lowland = 1 - MathOps.Smoothstep(220, 650, channel - sea);
		float margin = (1 - MathOps.Smoothstep(70, 160, rise)) * (1 - MathOps.Smoothstep(4_000, 30_000, (float)bankUpstreamKm2));
		return Math.Max(MathF.BitIncrement(channel), bank - 0.76f * rise * supply * lowland * margin);
	}
}
