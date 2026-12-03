using System;
using SeatsioDotNet.Idempotency;

namespace SeatsioDotNet;

/// <summary>
/// The time during which the server remembers an idempotency key: 5 minutes from the first attempt of a write,
/// measured on a monotonic clock. Retrying with the same key is only safe while the window is open.
/// </summary>
public sealed class IdempotencyKeyWindow
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(5);

    private readonly IRetryClock _clock;
    private readonly TimeSpan _start;

    internal IdempotencyKeyWindow(IRetryClock clock)
    {
        _clock = clock;
        _start = clock.Now;
    }

    public bool IsOpen => IsOpenAfter(TimeSpan.Zero);

    public TimeSpan Remaining
    {
        get
        {
            var remaining = Length - (_clock.Now - _start);
            return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
        }
    }

    internal bool IsOpenAfter(TimeSpan delay) => _clock.Now + delay - _start <= Length;
}
