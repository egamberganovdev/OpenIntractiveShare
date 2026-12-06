namespace OpenInteractiveShare.Pc.Core;

/// <summary>
/// Small bounded-frame queue: under back-pressure the oldest frame is discarded
/// so latency cannot grow without bound.
///
/// The producer (screen capture) must never block and the consumer (TLS writer)
/// must never observe an inconsistent queue: permits and items are mutated under
/// the same lock, and a permit that outlives its item (which can happen when
/// <see cref="Clear"/> races with a producer) is skipped instead of throwing.
/// </summary>
public sealed class LatestFrameQueue
{
    private readonly int _capacity;
    private readonly Queue<Protocol.JpegFrame> _queue = new();
    private readonly object _gate = new();
    private readonly SemaphoreSlim _available = new(0);

    public LatestFrameQueue(int capacity = 2)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _capacity = capacity;
    }

    public int Capacity => _capacity;
    public long DroppedCount;
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _queue.Count;
            }
        }
    }

    /// <summary>Returns false when an older frame had to be dropped.</summary>
    public bool Enqueue(Protocol.JpegFrame frame)
    {
        bool dropped;
        lock (_gate)
        {
            dropped = _queue.Count >= _capacity;
            if (dropped)
            {
                _queue.Dequeue();
                DroppedCount++;
            }

            _queue.Enqueue(frame);
            // Released under the same lock as the queue mutation so a concurrent
            // Clear() can never leave a permit without an item behind it.
            _available.Release();
        }

        return !dropped;
    }

    public async ValueTask<Protocol.JpegFrame> DequeueAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await _available.WaitAsync(cancellationToken).ConfigureAwait(false);
            lock (_gate)
            {
                if (_queue.Count > 0)
                {
                    return _queue.Dequeue();
                }
            }

            // Permit without an item: the queue was cleared while this wait was
            // completing. Skip the stale permit and wait again.
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            int drained = _queue.Count;
            _queue.Clear();
            for (int i = 0; i < drained; i++)
            {
                _available.Wait(0);
            }
        }
    }
}
