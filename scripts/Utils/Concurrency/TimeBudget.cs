using System.Diagnostics;

namespace World.Utils;

/// <summary>同一轮工作共享的单调时钟截止时间，传递副本不会重新计时。</summary>
internal readonly struct TimeBudget
{
	readonly long _start;
	readonly double _milliseconds;

	internal TimeBudget(double milliseconds) : this(Stopwatch.GetTimestamp(), milliseconds) { }

	TimeBudget(long start, double milliseconds)
	{
		_start = start;
		_milliseconds = milliseconds;
	}

	internal double ElapsedMs => Stopwatch.GetElapsedTime(_start).TotalMilliseconds;
	internal bool Expired => ElapsedMs >= _milliseconds;

	/// <summary>从剩余时间中分给下一段工作，截止时间不会晚于本轮原截止时间。</summary>
	internal TimeBudget LimitRemaining(double milliseconds)
	{
		long now = Stopwatch.GetTimestamp();
		double remaining = _milliseconds - Stopwatch.GetElapsedTime(_start, now).TotalMilliseconds;
		return new TimeBudget(now, System.Math.Min(remaining, milliseconds));
	}

	// 不可中断的操作按上次耗时预留。预留不超过半轮，短预算也能继续推进。
	internal bool CanStart(double estimateMs)
		=> ElapsedMs + System.Math.Min(estimateMs, _milliseconds * 0.5) < _milliseconds;
}
