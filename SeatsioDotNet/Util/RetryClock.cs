using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SeatsioDotNet.Util;

internal interface IRetryClock
{
    TimeSpan MonotonicElapsed { get; }

    Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken);
}

internal sealed class SystemRetryClock : IRetryClock
{
    public static readonly SystemRetryClock Instance = new();

    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public TimeSpan MonotonicElapsed => _stopwatch.Elapsed;

    public Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}
