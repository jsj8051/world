namespace World.Utils;

/// <summary>基于 SplitMix64 的确定性随机序列。沿用已有种子偏移和一次预热。</summary>
public sealed class DeterministicRandom
{
	const ulong Increment = 0x9E3779B97F4A7C15UL;
	ulong _state;

	public DeterministicRandom(int seed)
	{
		_state = unchecked((ulong)seed + Increment);
		NextDouble();
	}

	public double NextDouble()
	{
		_state += Increment;
		ulong bits = _state;
		bits = (bits ^ (bits >> 30)) * 0xBF58476D1CE4E5B9UL;
		bits = (bits ^ (bits >> 27)) * 0x94D049BB133111EBUL;
		bits ^= bits >> 31;
		return (bits >> 11) * (1.0 / (1UL << 53));
	}
}
