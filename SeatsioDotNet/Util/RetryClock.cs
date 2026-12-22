using System;
using System.Threading;
using System.Threading.Tasks;

namespace SeatsioDotNet.Util;

internal interface IRetryClock
{
    Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken);
}

internal sealed class SystemRetryClock : IRetryClock
{
    public static readonly SystemRetryClock Instance = new();

    public Task SleepAsync(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}
