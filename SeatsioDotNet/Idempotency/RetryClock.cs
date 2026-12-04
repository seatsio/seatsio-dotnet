using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SeatsioDotNet.Idempotency;

internal interface IRetryClock
{
    TimeSpan Elapsed { get; }

    Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken);

    long JitterMs(long maxMsInclusive);
}

internal sealed class SystemRetryClock : IRetryClock
{
    public static readonly SystemRetryClock Instance = new();

    public TimeSpan Elapsed => Stopwatch.GetElapsedTime(0);

    public Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);

    public long JitterMs(long maxMsInclusive) => Random.Shared.NextInt64(0, maxMsInclusive + 1);
}
