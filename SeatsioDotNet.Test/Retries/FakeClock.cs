using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SeatsioDotNet.Util;

namespace SeatsioDotNet.Test.Retries;

internal sealed class FakeClock : IRetryClock
{
    private readonly object _lock = new();
    private TimeSpan _now;
    private readonly List<TimeSpan> _sleeps = new();

    public Action BeforeSleep { get; set; } = () => { };
    public Action OnSleep { get; set; } = () => { };

    public TimeSpan MonotonicElapsed
    {
        get
        {
            lock (_lock)
            {
                return _now;
            }
        }
    }

    public void Advance(TimeSpan time)
    {
        lock (_lock)
        {
            _now += time;
        }
    }

    public List<TimeSpan> Sleeps
    {
        get
        {
            lock (_lock)
            {
                return new List<TimeSpan>(_sleeps);
            }
        }
    }

    public Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        BeforeSleep();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            _sleeps.Add(delay);
            _now += delay;
        }

        OnSleep();
        return Task.CompletedTask;
    }
}
