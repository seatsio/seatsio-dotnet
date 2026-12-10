using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SeatsioDotNet.Util;

// The time source of the retry loop, so that tests don't wait.
internal interface IRetryClock
{
    // Time since some fixed point, which only moves forward.
    TimeSpan Elapsed { get; }

    Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken);
}

internal sealed class SystemRetryClock : IRetryClock
{
    public static readonly SystemRetryClock Instance = new();

    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public TimeSpan Elapsed => _stopwatch.Elapsed;

    public Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}
