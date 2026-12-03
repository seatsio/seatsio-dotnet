using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace SeatsioDotNet.Idempotency;

/// <summary>Time, sleeping and randomness for the retry loop, so tests can replace them.</summary>
internal interface IRetryClock
{
    /// <summary>Monotonic time; only differences are meaningful.</summary>
    TimeSpan Now { get; }

    Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken);

    /// <returns>a random number of milliseconds between 0 and <paramref name="maxInclusive"/>, both included</returns>
    long Jitter(long maxInclusive);
}

internal sealed class SystemRetryClock : IRetryClock
{
    public static readonly SystemRetryClock Instance = new();

    public TimeSpan Now => Stopwatch.GetElapsedTime(0);

    public Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);

    public long Jitter(long maxInclusive) => Random.Shared.NextInt64(0, maxInclusive + 1);
}
