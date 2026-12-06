namespace OpenInteractiveShare.Pc.Core;

public sealed class AdaptiveQualityController
{
    private readonly int _minQuality;
    private readonly int _maxQuality;
    private int _framesSinceChange;
    private bool _backoff;

    public AdaptiveQualityController(int initialQuality = 65, int minQuality = 35, int maxQuality = 85)
    {
        if (minQuality < 1 || maxQuality > 100 || minQuality > maxQuality)
        {
            throw new ArgumentOutOfRangeException(nameof(minQuality));
        }

        CurrentQuality = Math.Clamp(initialQuality, minQuality, maxQuality);
        _minQuality = minQuality;
        _maxQuality = maxQuality;
    }

    public int CurrentQuality { get; private set; }

    /// <summary>
    /// Call once per encoded frame. A drop or a slow send lowers quality quickly;
    /// quality recovers slowly after a run of fast frames.
    /// </summary>
    public int Report(int encodeAndQueueMs, bool dropped)
    {
        _framesSinceChange++;

        if (dropped || encodeAndQueueMs > 100)
        {
            if (!_backoff)
            {
                CurrentQuality = Math.Max(_minQuality, CurrentQuality - 5);
                _backoff = true;
                _framesSinceChange = 0;
            }
        }
        else if (_backoff && encodeAndQueueMs < 60)
        {
            _backoff = false;
            _framesSinceChange = 0;
        }
        else if (!_backoff && encodeAndQueueMs < 28 && _framesSinceChange >= 30)
        {
            CurrentQuality = Math.Min(_maxQuality, CurrentQuality + 2);
            _framesSinceChange = 0;
        }

        return CurrentQuality;
    }
}
