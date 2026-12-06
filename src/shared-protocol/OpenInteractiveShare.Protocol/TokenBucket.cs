namespace OpenInteractiveShare.Protocol;

/// <summary>
/// Deterministic token bucket used to bound touch/control input rates.
/// Callers supply a monotonic millisecond timestamp so tests do not depend on wall time.
/// </summary>
public sealed class TokenBucket
{
    private readonly double _ratePerSecond;
    private readonly double _capacity;
    private double _tokens;
    private long _lastMs;
    private bool _initialized;

    public TokenBucket(double ratePerSecond, double capacity)
    {
        if (ratePerSecond <= 0 || capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ratePerSecond));
        }

        _ratePerSecond = ratePerSecond;
        _capacity = capacity;
    }

    public bool TryTake(long nowMs, double cost = 1.0)
    {
        if (cost < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cost));
        }

        if (!_initialized)
        {
            _tokens = _capacity;
            _lastMs = nowMs;
            _initialized = true;
        }
        else
        {
            long elapsed = Math.Max(0, nowMs - _lastMs);
            _tokens = Math.Min(_capacity, _tokens + (elapsed / 1000.0) * _ratePerSecond);
            _lastMs = nowMs;
        }

        if (_tokens + 1e-9 < cost)
        {
            return false;
        }

        _tokens -= cost;
        return true;
    }
}
