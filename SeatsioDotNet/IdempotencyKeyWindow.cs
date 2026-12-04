using System;
using SeatsioDotNet.Idempotency;

namespace SeatsioDotNet;

public sealed class IdempotencyKeyWindow
{
    public static readonly TimeSpan Length = TimeSpan.FromMinutes(5);

    private readonly IRetryClock _clock;
    private readonly TimeSpan _start;

    internal IdempotencyKeyWindow(IRetryClock clock)
    {
        _clock = clock;
        _start = clock.Elapsed;
    }

    internal TimeSpan Start => _start;

    public bool IsOpen => IsOpenAfter(TimeSpan.Zero);

    internal bool IsOpenAfter(TimeSpan delay) => _clock.Elapsed + delay - _start <= Length;
}
