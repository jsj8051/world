using System;

namespace World.Utils;

/// <summary>从当前值平滑移向目标，途中换向时沿用上一帧的实际值。</summary>
public sealed class SmoothTransition<T>(T initial, Func<T, T, float, T> interpolate) where T : IEquatable<T>
{
    T _start = initial;
    T _target = initial;
    double _elapsed;

    public T Value { get; private set; } = initial;

    public void Reset(T value) => Value = _start = _target = value;

    public void Retarget(T target)
    {
        if (_target.Equals(target)) return;
        _start = Value;
        _target = target;
        _elapsed = 0;
    }

    public bool Advance(double delta, double duration)
    {
        if (Value.Equals(_target) || !double.IsFinite(delta) || delta < 0) return false;
        _elapsed += delta;
        if (_elapsed >= duration || !double.IsFinite(duration))
        {
            Value = _target;
            return true;
        }
        float t = (float)(_elapsed / duration);
        var next = interpolate(_start, _target, t * t * (3f - 2f * t));
        if (Value.Equals(next)) return false;
        Value = next;
        return true;
    }
}
