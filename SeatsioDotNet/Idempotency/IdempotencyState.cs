using System.Collections.Generic;

namespace SeatsioDotNet.Idempotency;

/// <summary>
/// State shared by a client and every client derived from it: which routes have shown that they honor
/// idempotency keys, how many "ignored" answers were seen, the clock and the maximum number of retries.
/// </summary>
internal sealed class IdempotencyState
{
    public const int MaxRememberedRoutes = 1000;

    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, bool>>> _routes = new();
    private readonly LinkedList<KeyValuePair<string, bool>> _accessOrder = new();
    private long _ignoredCount;
    private volatile int _maxRetries;

    public IdempotencyState(int maxRetries, IRetryClock clock)
    {
        _maxRetries = maxRetries;
        Clock = clock;
    }

    public IRetryClock Clock { get; }

    public int MaxRetries
    {
        get => _maxRetries;
        set => _maxRetries = value;
    }

    public long IgnoredCount
    {
        get
        {
            lock (_lock)
            {
                return _ignoredCount;
            }
        }
    }

    public void Remember(string route, IdempotencyKeyStatus? status, long ignoredCountAtStart)
    {
        if (status == null)
        {
            return;
        }

        lock (_lock)
        {
            if (status == IdempotencyKeyStatus.Ignored)
            {
                _ignoredCount++;
                _routes.Clear();
                _accessOrder.Clear();
                Put(route, false);
            }
            else if (_ignoredCount == ignoredCountAtStart)
            {
                Put(route, true);
            }
        }
    }

    public bool HonorsKeys(string route)
    {
        lock (_lock)
        {
            if (!_routes.TryGetValue(route, out var node))
            {
                return false;
            }

            Touch(node);
            return node.Value.Value;
        }
    }

    internal int RememberedRouteCount
    {
        get
        {
            lock (_lock)
            {
                return _routes.Count;
            }
        }
    }

    private void Put(string route, bool honorsKeys)
    {
        if (_routes.TryGetValue(route, out var existing))
        {
            _accessOrder.Remove(existing);
        }

        var node = _accessOrder.AddLast(new KeyValuePair<string, bool>(route, honorsKeys));
        _routes[route] = node;

        if (_routes.Count > MaxRememberedRoutes)
        {
            var eldest = _accessOrder.First!;
            _accessOrder.RemoveFirst();
            _routes.Remove(eldest.Value.Key);
        }
    }

    private void Touch(LinkedListNode<KeyValuePair<string, bool>> node)
    {
        _accessOrder.Remove(node);
        _accessOrder.AddLast(node);
    }
}
