using System.Collections.Generic;

namespace SeatsioDotNet.Idempotency;

// The writes made with one chosen key. The server times the key from the first write that reached it, so every
// write and retry with the key is bounded by the earliest window that may have reached the server, including
// that of a write still in flight, whatever order the answers come back in.
internal sealed class KeyHistory
{
    private readonly object _lock = new();
    private readonly List<IdempotencyKeyWindow> _inFlight = new();
    private IdempotencyKeyWindow _windowOfFirstSentWrite;

    public KeyHistory(IdempotencyKeyWindow windowOfFirstSentWrite)
    {
        _windowOfFirstSentWrite = windowOfFirstSentWrite;
    }

    public IdempotencyKeyWindow WindowOfFirstSentWrite
    {
        get
        {
            lock (_lock)
            {
                return _windowOfFirstSentWrite;
            }
        }
    }

    public void Sending(IdempotencyKeyWindow window)
    {
        lock (_lock)
        {
            _inFlight.Add(window);
        }
    }

    public void Done(IdempotencyKeyWindow window)
    {
        lock (_lock)
        {
            _inFlight.Remove(window);
        }
    }

    public void WriteMayHaveReachedServer(IdempotencyKeyWindow window)
    {
        lock (_lock)
        {
            _windowOfFirstSentWrite = Earlier(_windowOfFirstSentWrite, window);
        }
    }

    public IdempotencyKeyWindow EarliestWindowBounding(IdempotencyKeyWindow own)
    {
        lock (_lock)
        {
            var earliest = Earlier(own, _windowOfFirstSentWrite);
            foreach (var window in _inFlight)
            {
                earliest = Earlier(earliest, window);
            }

            return earliest;
        }
    }

    private static IdempotencyKeyWindow Earlier(IdempotencyKeyWindow a, IdempotencyKeyWindow b)
    {
        if (a == null)
        {
            return b;
        }

        return b != null && b.Start < a.Start ? b : a;
    }
}
