using System.Threading;

namespace SeatsioDotNet.Idempotency;

internal sealed class HandlerMaxRetries
{
    private static readonly AsyncLocal<HandlerMaxRetries> CurrentCall = new();

    private volatile object _value;

    public int? Value => (int?) _value;

    public static HandlerMaxRetries StartCall()
    {
        var holder = new HandlerMaxRetries();
        CurrentCall.Value = holder;
        return holder;
    }

    public static void Report(int maxRetries)
    {
        var holder = CurrentCall.Value;
        if (holder != null)
        {
            holder._value = maxRetries;
        }
    }
}
